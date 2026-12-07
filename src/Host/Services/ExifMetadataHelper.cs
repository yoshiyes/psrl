using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.Tiff;
using Meziantou.Framework.Imaging.Metadata;
using NodaTime;
using ExifProfile = Meziantou.Framework.Imaging.Metadata.ExifProfile;
using MetadataDirectory = MetadataExtractor.Directory;

namespace Passerelle.Host.Services;

internal sealed record ExtractedExifMetadata(
    string? CameraMake,
    string? CameraModel,
    string? LensModel,
    string? FocalLength,
    string? Aperture,
    string? ShutterSpeed,
    int? Iso,
    Instant? TakenAt,
    double? Latitude,
    double? Longitude);

/// <summary>
///     Helper class to extract EXIF metadata from an image.
/// </summary>
internal static class ExifMetadataHelper
{
    private const ushort TagOrientation = 0x0112;
    private const ushort TagExifIfdPointer = 0x8769;
    private const ushort TagGpsIfdPointer = 0x8825;

    private const ushort TagGpsVersionId = 0x0000;
    private const ushort TagGpsLatitudeRef = 0x0001;
    private const ushort TagGpsLatitude = 0x0002;
    private const ushort TagGpsLongitudeRef = 0x0003;
    private const ushort TagGpsLongitude = 0x0004;

    private const ushort TypeByte = 1;
    private const ushort TypeAscii = 2;
    private const ushort TypeShort = 3;
    private const ushort TypeLong = 4;
    private const ushort TypeRational = 5;
    private const ushort TypeUndefined = 7;
    private const ushort TypeSLong = 9;
    private const ushort TypeSRational = 10;

    private static readonly ExtractedExifMetadata EmptyMetadata =
        new(null, null, null, null, null, null, null, null, null, null);

    /// <summary>
    ///     Extracts EXIF metadata from the specified image stream.
    /// </summary>
    /// <param name="imageStream">The stream containing the image data to read.</param>
    /// <returns>
    ///     The extracted EXIF metadata, or empty metadata if the image metadata cannot be read or processed.
    /// </returns>
    public static ExtractedExifMetadata Extract(Stream imageStream)
    {
        try
        {
            IReadOnlyList<MetadataDirectory> directories = ImageMetadataReader.ReadMetadata(imageStream);

            return ExtractFromDirectories(directories);
        }
        catch (Exception ex) when (ex is ImageProcessingException or IOException)
        {
            return EmptyMetadata;
        }
    }

    /// <summary>
    ///     Extracts camera, exposure, capture date, and GPS metadata from the specified EXIF profile.
    /// </summary>
    /// <param name="profile">The EXIF profile to read, or null if no EXIF metadata is available.</param>
    /// <returns>
    ///     The extracted EXIF metadata, or empty metadata if the profile is null, invalid, or cannot be processed.
    /// </returns>
    public static ExtractedExifMetadata Extract(ExifProfile? profile)
    {
        if (profile is null)
            return EmptyMetadata;

        ReadOnlySpan<byte> tiff = GetTiffSpan(profile.Data.Span);

        if (tiff.Length < 8)
            return EmptyMetadata;

        try
        {
            using var ms = new MemoryStream([.. tiff], writable: false);
            IReadOnlyList<MetadataDirectory> directories = TiffMetadataReader.ReadMetadata(ms);
            
            return ExtractFromDirectories(directories);
        }
        catch (Exception ex) when (ex is ImageProcessingException or IOException)
        {
            return EmptyMetadata;
        }
    }

    private static ExtractedExifMetadata ExtractFromDirectories(IReadOnlyList<MetadataDirectory> directories)
    {
        ExifIfd0Directory? ifd0 = directories.OfType<ExifIfd0Directory>().FirstOrDefault();
        ExifSubIfdDirectory? subIfd = directories.OfType<ExifSubIfdDirectory>().FirstOrDefault();
        GpsDirectory? gps = directories.OfType<GpsDirectory>().FirstOrDefault();

        string? cameraMake = CleanExifString(ifd0?.GetString(ExifDirectoryBase.TagMake), 100);
        string? cameraModel = CleanExifString(ifd0?.GetString(ExifDirectoryBase.TagModel), 100);
        string? lensModel = CleanExifString(subIfd?.GetString(ExifDirectoryBase.TagLensModel), 160);
        string? focalLength = FormatFocalLength(subIfd);
        string? aperture = FormatAperture(subIfd);
        string? shutterSpeed = FormatShutterSpeed(subIfd);
        int? iso = ExtractIso(subIfd);
        Instant? takenAt = ExtractTakenAt(ifd0, subIfd);

        double? latitude = null;
        double? longitude = null;
        
        if (gps is not null && gps.TryGetGeoLocation(out GeoLocation geo) && !geo.IsZero)
        {
            latitude = Math.Round(geo.Latitude, 6);
            longitude = Math.Round(geo.Longitude, 6);
        }

        return new ExtractedExifMetadata(
            cameraMake,
            cameraModel,
            lensModel,
            focalLength,
            aperture,
            shutterSpeed,
            iso,
            takenAt,
            latitude,
            longitude);
    }

    private static string? FormatFocalLength(ExifSubIfdDirectory? subIfd)
    {
        if (subIfd is null)
            return null;

        if (subIfd.TryGetRational(ExifDirectoryBase.TagFocalLength, out Rational focal) &&
            focal.Denominator != 0)
        {
            double mm = focal.ToDouble();

            if (mm > 0)
                return $"{mm.ToString("0.#", CultureInfo.InvariantCulture)} mm";
        }

        if (subIfd.TryGetInt32(ExifDirectoryBase.Tag35MMFilmEquivFocalLength, out int focal35) &&
            focal35 > 0)
        {
            return $"{focal35} mm";
        }

        return null;
    }

    private static string? FormatAperture(ExifSubIfdDirectory? subIfd)
    {
        if (subIfd is not null &&
            subIfd.TryGetRational(ExifDirectoryBase.TagFNumber, out Rational fNumber) &&
            fNumber.Denominator != 0)
        {
            double val = fNumber.ToDouble();

            if (val > 0)
                return $"f/{val.ToString("0.#", CultureInfo.InvariantCulture)}";
        }

        return null;
    }

    private static string? FormatShutterSpeed(ExifSubIfdDirectory? subIfd)
    {
        if (subIfd is null ||
            !subIfd.TryGetRational(ExifDirectoryBase.TagExposureTime, out Rational exposure) ||
            exposure.Denominator == 0 ||
            exposure.Numerator == 0)
        {
            return null;
        }

        double seconds = exposure.ToDouble();

        if (seconds <= 0)
            return null;

        if (seconds >= 1.0)
            return $"{seconds.ToString("0.##", CultureInfo.InvariantCulture)} s";

        long reciprocal = (long)Math.Round(1.0 / seconds);

        return reciprocal > 1
            ? $"1/{reciprocal} s"
            : $"{seconds.ToString("0.###", CultureInfo.InvariantCulture)} s";
    }

    private static int? ExtractIso(ExifSubIfdDirectory? subIfd)
    {
        if (subIfd is null)
            return null;

        if (subIfd.TryGetInt32(ExifDirectoryBase.TagIsoEquivalent, out int iso) && iso > 0)
            return iso;

        if (subIfd.GetObject(ExifDirectoryBase.TagIsoEquivalent) is ushort[] { Length: > 0 } isoShorts &&
            isoShorts[0] > 0)
        {
            return isoShorts[0];
        }

        if (subIfd.TryGetInt32(ExifDirectoryBase.TagRecommendedExposureIndex, out int rei) && rei > 0)
            return rei;

        return null;
    }

    private static Instant? ExtractTakenAt(ExifIfd0Directory? ifd0, ExifSubIfdDirectory? subIfd)
    {
        if (TryParseDirectoryDateTime(subIfd, ExifDirectoryBase.TagDateTimeOriginal, out Instant original))
            return original;

        if (TryParseDirectoryDateTime(subIfd, ExifDirectoryBase.TagDateTimeDigitized, out Instant digitized))
            return digitized;

        if (TryParseDirectoryDateTime(ifd0, ExifDirectoryBase.TagDateTime, out Instant modified))
            return modified;

        return null;
    }

    private static bool TryParseDirectoryDateTime(MetadataDirectory? directory, int tagType, out Instant instant)
    {
        instant = default;

        if (directory is null)
            return false;

        if (directory.TryGetDateTime(tagType, out DateTime dt))
        {
            instant = Instant.FromDateTimeUtc(DateTime.SpecifyKind(dt, DateTimeKind.Utc));

            return true;
        }

        string? rawDate = directory.GetString(tagType);

        if (string.IsNullOrWhiteSpace(rawDate))
            return false;

        string cleaned = rawDate.Replace("\0", string.Empty).Trim();
        string[] formats =
        [
            "yyyy:MM:dd HH:mm:ss",
            "yyyy-MM-dd HH:mm:ss",
            "yyyy:MM:dd HH:mm",
            "yyyy-MM-ddTHH:mm:ss"
        ];

        if (DateTime.TryParseExact(cleaned, formats, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime parsed))
        {
            instant = Instant.FromDateTimeUtc(DateTime.SpecifyKind(parsed, DateTimeKind.Utc));

            return true;
        }

        return false;
    }

    public static ExifProfile? RemoveGps(ExifProfile? profile)
    {
        if (profile is null)
            return null;

        ReadOnlySpan<byte> tiff = GetTiffSpan(profile.Data.Span);

        if (!TryParseRawIfds(tiff, out bool littleEndian, out List<RawIfdEntry> ifd0, out List<RawIfdEntry> exifIfd))
            return null;

        byte[]? rebuilt = RebuildTiff(littleEndian, ifd0, exifIfd, gpsIfd: null);

        return rebuilt is null ? null : new ExifProfile(new MetadataBlob(rebuilt));
    }

    public static ExifProfile? SetGps(ExifProfile? profile, double? latitude, double? longitude)
    {
        if (!latitude.HasValue || !longitude.HasValue)
            return RemoveGps(profile);

        bool littleEndian = true;
        List<RawIfdEntry> ifd0 = [];
        List<RawIfdEntry> exifIfd = [];

        if (profile is not null)
        {
            ReadOnlySpan<byte> tiff = GetTiffSpan(profile.Data.Span);
            TryParseRawIfds(tiff, out littleEndian, out ifd0, out exifIfd);
        }

        double lat = Math.Clamp(latitude.Value, -90d, 90d);
        double lon = Math.Clamp(longitude.Value, -180d, 180d);

        List<NormalizedIfdEntry> gpsEntries =
        [
            new(TagGpsVersionId, TypeByte, 4, [2, 3, 0, 0]),
            new(TagGpsLatitudeRef, TypeAscii, 2, Encoding.ASCII.GetBytes(lat >= 0 ? "N\0" : "S\0")),
            new(TagGpsLatitude, TypeRational, 3, EncodeDmsLittleEndian(Math.Abs(lat))),
            new(TagGpsLongitudeRef, TypeAscii, 2, Encoding.ASCII.GetBytes(lon >= 0 ? "E\0" : "W\0")),
            new(TagGpsLongitude, TypeRational, 3, EncodeDmsLittleEndian(Math.Abs(lon)))
        ];

        byte[]? rebuilt = RebuildTiff(littleEndian, ifd0, exifIfd, gpsEntries);

        return rebuilt is null ? null : new ExifProfile(new MetadataBlob(rebuilt));
    }

    public static string? CleanExifString(string? input, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(input))
            return null;

        string cleaned = input.Replace("\0", string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(cleaned))
            return null;

        return cleaned.Length > maxLength ? cleaned[..maxLength].Trim() : cleaned;
    }

    private static ReadOnlySpan<byte> GetTiffSpan(ReadOnlySpan<byte> raw)
    {
        if (raw.Length >= 6 &&
            raw[0] == (byte)'E' &&
            raw[1] == (byte)'x' &&
            raw[2] == (byte)'i' &&
            raw[3] == (byte)'f' &&
            raw[4] == 0 &&
            raw[5] == 0)
        {
            return raw[6..];
        }

        return raw;
    }

    // Minimal raw IFD reader/writer used exclusively by RemoveGps / SetGps because MetadataExtractor is read-only.
    private static bool TryParseRawIfds(
        ReadOnlySpan<byte> tiff,
        out bool littleEndian,
        out List<RawIfdEntry> ifd0,
        out List<RawIfdEntry> exifIfd)
    {
        littleEndian = true;
        ifd0 = [];
        exifIfd = [];

        if (tiff.Length < 8)
            return false;

        switch (tiff[0])
        {
            case (byte)'I' when tiff[1] == (byte)'I':
                littleEndian = true;
                break;
            case (byte)'M' when tiff[1] == (byte)'M':
                littleEndian = false;
                break;
            default:
                return false;
        }

        if (ReadUInt16(tiff[2..4], littleEndian) != 42)
            return false;

        uint ifd0Offset = ReadUInt32(tiff[4..8], littleEndian);

        if (!TryReadIfd(tiff, ifd0Offset, littleEndian, out ifd0))
            return false;

        if (TryGetPointer(ifd0, TagExifIfdPointer, littleEndian, out uint exifOffset))
            TryReadIfd(tiff, exifOffset, littleEndian, out exifIfd);

        return true;
    }

    private static bool TryReadIfd(
        ReadOnlySpan<byte> tiff,
        uint offset,
        bool littleEndian,
        out List<RawIfdEntry> entries)
    {
        entries = [];

        if (offset < 8 || offset > int.MaxValue - 2 || (int)offset + 2 > tiff.Length)
            return false;

        int pos = (int)offset;
        ushort count = ReadUInt16(tiff.Slice(pos, 2), littleEndian);
        pos += 2;

        if (count > 512 || pos + (count * 12) > tiff.Length)
            return false;

        HashSet<ushort> seenTags = [];

        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> entrySpan = tiff.Slice(pos + (i * 12), 12);
            ushort tag = ReadUInt16(entrySpan[..2], littleEndian);
            ushort type = ReadUInt16(entrySpan.Slice(2, 2), littleEndian);
            uint valueCount = ReadUInt32(entrySpan.Slice(4, 4), littleEndian);
            ReadOnlySpan<byte> inlineOrOffset = entrySpan.Slice(8, 4);

            if (!seenTags.Add(tag))
                continue;

            int elementSize = GetTypeSize(type);

            if (elementSize <= 0 || valueCount > int.MaxValue / elementSize)
                continue;

            long totalBytesLong = (long)valueCount * elementSize;
            if (totalBytesLong > 65536)
                continue;

            int totalBytes = (int)totalBytesLong;
            byte[] data;

            if (totalBytes <= 4)
            {
                data = inlineOrOffset[..totalBytes].ToArray();
            }
            else
            {
                uint valueOffset = ReadUInt32(inlineOrOffset, littleEndian);

                if (valueOffset > int.MaxValue || (long)valueOffset + totalBytes > tiff.Length)
                    continue;

                data = tiff.Slice((int)valueOffset, totalBytes).ToArray();
            }

            entries.Add(new RawIfdEntry(tag, type, valueCount, data));
        }

        return true;
    }

    private static byte[]? RebuildTiff(
        bool sourceLittleEndian,
        List<RawIfdEntry> sourceIfd0,
        List<RawIfdEntry> sourceExifIfd,
        List<NormalizedIfdEntry>? gpsIfd)
    {
        List<NormalizedIfdEntry> ifd0Entries = [];

        foreach (RawIfdEntry entry in sourceIfd0)
        {
            if (entry.Tag == TagExifIfdPointer || entry.Tag == TagGpsIfdPointer)
                continue;

            if (entry.Tag == TagOrientation)
            {
                byte[] topLeft = new byte[2];
                BinaryPrimitives.WriteUInt16LittleEndian(topLeft, 1);
                ifd0Entries.Add(new NormalizedIfdEntry(TagOrientation, TypeShort, 1, topLeft));
                continue;
            }

            ifd0Entries.Add(NormalizeEntry(entry, sourceLittleEndian));
        }

        List<NormalizedIfdEntry> exifEntries = [];

        foreach (RawIfdEntry entry in sourceExifIfd)
        {
            exifEntries.Add(NormalizeEntry(entry, sourceLittleEndian));
        }

        bool hasExifIfd = exifEntries.Count > 0;
        bool hasGpsIfd = gpsIfd is { Count: > 0 };

        if (ifd0Entries.Count == 0 && !hasExifIfd && !hasGpsIfd)
            return null;

        int ifd0Count = ifd0Entries.Count + (hasExifIfd ? 1 : 0) + (hasGpsIfd ? 1 : 0);
        const int ifd0Offset = 8;
        int ifd0BlockSize = 2 + (ifd0Count * 12) + 4;

        using var buffer = new MemoryStream();
        Span<byte> header = stackalloc byte[8];
        header[0] = (byte)'I';
        header[1] = (byte)'I';
        BinaryPrimitives.WriteUInt16LittleEndian(header[2..4], 42);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..8], ifd0Offset);
        buffer.Write(header);

        long ifd0Pos = buffer.Position;

        buffer.Write(new byte[ifd0BlockSize]);

        uint exifIfdOffset = 0;

        if (hasExifIfd)
        {
            AlignEven(buffer);
            
            exifIfdOffset = (uint)buffer.Position;

            WriteIfd(buffer, exifEntries);
        }

        uint gpsIfdOffset = 0;

        if (hasGpsIfd)
        {
            AlignEven(buffer);
            
            gpsIfdOffset = (uint)buffer.Position;
            
            WriteIfd(buffer, gpsIfd!);
        }

        if (hasExifIfd)
        {
            byte[] ptr = new byte[4];

            BinaryPrimitives.WriteUInt32LittleEndian(ptr, exifIfdOffset);
            ifd0Entries.Add(new NormalizedIfdEntry(TagExifIfdPointer, TypeLong, 1, ptr));
        }

        if (hasGpsIfd)
        {
            byte[] ptr = new byte[4];

            BinaryPrimitives.WriteUInt32LittleEndian(ptr, gpsIfdOffset);
            ifd0Entries.Add(new NormalizedIfdEntry(TagGpsIfdPointer, TypeLong, 1, ptr));
        }

        WriteIfdAt(buffer, ifd0Pos, ifd0Entries);

        byte[] result = buffer.ToArray();

        return result.Length <= 65527 ? result : null;
    }

    private static void WriteIfd(MemoryStream stream, List<NormalizedIfdEntry> entries)
    {
        long tablePos = stream.Position;
        int tableSize = 2 + entries.Count * 12 + 4;
        
        stream.Write(new byte[tableSize]);
        WriteIfdAt(stream, tablePos, entries);
    }

    private static void WriteIfdAt(MemoryStream stream, long tablePos, List<NormalizedIfdEntry> entries)
    {
        entries.Sort(static (a, b) => a.Tag.CompareTo(b.Tag));

        byte[] table = new byte[2 + (entries.Count * 12) + 4];

        BinaryPrimitives.WriteUInt16LittleEndian(table.AsSpan(0, 2), (ushort)entries.Count);

        for (int i = 0; i < entries.Count; i++)
        {
            NormalizedIfdEntry entry = entries[i];
            Span<byte> slot = table.AsSpan(2 + (i * 12), 12);
            BinaryPrimitives.WriteUInt16LittleEndian(slot[..2], entry.Tag);
            BinaryPrimitives.WriteUInt16LittleEndian(slot.Slice(2, 2), entry.Type);
            BinaryPrimitives.WriteUInt32LittleEndian(slot.Slice(4, 4), entry.Count);

            if (entry.DataLittleEndian.Length <= 4)
            {
                entry.DataLittleEndian.CopyTo(slot.Slice(8, 4));
            }
            else
            {
                stream.Seek(0, SeekOrigin.End);
                AlignEven(stream);

                uint dataOffset = (uint)stream.Position;

                stream.Write(entry.DataLittleEndian);
                BinaryPrimitives.WriteUInt32LittleEndian(slot.Slice(8, 4), dataOffset);
            }
        }

        long savedEnd = stream.Length;

        stream.Seek(tablePos, SeekOrigin.Begin);
        stream.Write(table);
        stream.Seek(savedEnd, SeekOrigin.Begin);
    }

    private static void AlignEven(MemoryStream stream)
    {
        if ((stream.Position & 1) != 0)
            stream.WriteByte(0);
    }

    private static NormalizedIfdEntry NormalizeEntry(RawIfdEntry entry, bool sourceLittleEndian)
    {
        if (sourceLittleEndian)
            return new NormalizedIfdEntry(entry.Tag, entry.Type, entry.Count, entry.Data);

        byte[] converted = new byte[entry.Data.Length];
        int elemSize = GetTypeSize(entry.Type);

        switch (entry.Type)
        {
            case TypeShort when elemSize == 2:
                for (int i = 0; i + 2 <= entry.Data.Length; i += 2)
                {
                    ushort v = BinaryPrimitives.ReadUInt16BigEndian(entry.Data.AsSpan(i, 2));

                    BinaryPrimitives.WriteUInt16LittleEndian(converted.AsSpan(i, 2), v);
                }
                break;

            case TypeLong or TypeSLong when elemSize == 4:
                for (int i = 0; i + 4 <= entry.Data.Length; i += 4)
                {
                    uint v = BinaryPrimitives.ReadUInt32BigEndian(entry.Data.AsSpan(i, 4));

                    BinaryPrimitives.WriteUInt32LittleEndian(converted.AsSpan(i, 4), v);
                }
                break;

            case TypeRational or TypeSRational when elemSize == 8:
                for (int i = 0; i + 8 <= entry.Data.Length; i += 8)
                {
                    uint num = BinaryPrimitives.ReadUInt32BigEndian(entry.Data.AsSpan(i, 4));
                    uint den = BinaryPrimitives.ReadUInt32BigEndian(entry.Data.AsSpan(i + 4, 4));

                    BinaryPrimitives.WriteUInt32LittleEndian(converted.AsSpan(i, 4), num);
                    BinaryPrimitives.WriteUInt32LittleEndian(converted.AsSpan(i + 4, 4), den);
                }
                break;

            default:
                entry.Data.CopyTo(converted, 0);
                break;
        }

        return new NormalizedIfdEntry(entry.Tag, entry.Type, entry.Count, converted);
    }

    private static byte[] EncodeDmsLittleEndian(double absoluteCoordinate)
    {
        uint degrees = (uint)Math.Floor(absoluteCoordinate);
        double minutesFull = (absoluteCoordinate - degrees) * 60.0;
        uint minutes = (uint)Math.Floor(minutesFull);
        double seconds = (minutesFull - minutes) * 60.0;
        uint secondsScaled = (uint)Math.Round(seconds * 10000.0);
        byte[] bytes = new byte[24];

        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0, 4), degrees);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4, 4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8, 4), minutes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(12, 4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(16, 4), secondsScaled);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(20, 4), 10000);

        return bytes;
    }

    private static bool TryGetPointer(List<RawIfdEntry> entries, ushort tag, bool littleEndian, out uint offset)
    {
        offset = 0;
        
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i].Tag != tag || entries[i].Data.Length < 4)
                continue;

            offset = ReadUInt32(entries[i].Data.AsSpan(0, 4), littleEndian);

            return offset >= 8;
        }

        return false;
    }

    private static int GetTypeSize(ushort type) => type switch
    {
        TypeByte or TypeAscii or 6 or TypeUndefined => 1,
        TypeShort or 8 => 2,
        TypeLong or TypeSLong or 11 or 13 => 4,
        TypeRational or TypeSRational or 12 => 8,
        _ => 0
    };

    private static ushort ReadUInt16(ReadOnlySpan<byte> span, bool littleEndian) =>
        littleEndian ? BinaryPrimitives.ReadUInt16LittleEndian(span) : BinaryPrimitives.ReadUInt16BigEndian(span);

    private static uint ReadUInt32(ReadOnlySpan<byte> span, bool littleEndian) =>
        littleEndian ? BinaryPrimitives.ReadUInt32LittleEndian(span) : BinaryPrimitives.ReadUInt32BigEndian(span);

    private sealed record RawIfdEntry(ushort Tag, ushort Type, uint Count, byte[] Data);

    private sealed record NormalizedIfdEntry(ushort Tag, ushort Type, uint Count, byte[] DataLittleEndian);
}
