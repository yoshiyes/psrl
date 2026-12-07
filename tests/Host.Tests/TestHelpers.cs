using System.Buffers.Binary;
using System.Text;
using Meziantou.Framework.Imaging;
using Meziantou.Framework.Imaging.Formats;
using Meziantou.Framework.Imaging.Metadata;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;

namespace Passerelle.Host.Tests;

internal static class TestHelpers
{
    public static IConfiguration CreateConfiguration(params (string Key, string? Value)[] entries)
    {
        var dict = entries.ToDictionary(e => e.Key, e => e.Value);

        return new ConfigurationBuilder()
            .AddInMemoryCollection(dict)
            .Build();
    }

    public static IWebHostEnvironment CreateWebHostEnvironment(string contentRootPath) =>
        new FakeWebHostEnvironment(contentRootPath);

    public static IFormFile CreateFormFile(byte[] content, string fileName, string contentType = "application/octet-stream")
    {
        var stream = new MemoryStream(content);

        return new FormFile(stream, 0, content.Length, "file", fileName)
        {
            Headers = new HeaderDictionary(),
            ContentType = contentType
        };
    }

    public static byte[] CreateSampleImageBytes(
        int width,
        int height,
        ImageEncoder encoder,
        ExifProfile? exif = null,
        XmpProfile? xmp = null,
        ExifOrientation orientation = ExifOrientation.TopLeft)
    {
        using var img = new Image<Rgb24>(width, height, new Rgb24(42, 120, 210));
        img.Metadata.Orientation = orientation;
        img.Metadata.ExifProfile = exif;
        img.Metadata.XmpProfile = xmp;

        using var ms = new MemoryStream();
        
        img.Save(ms, encoder);

        return ms.ToArray();
    }

    public static ExifProfile CreateSampleExifProfile(bool littleEndian = true, bool includeGps = true)
    {
        byte[] tiff = BuildSampleTiffExif(littleEndian, includeGps);
        
        return new ExifProfile(new MetadataBlob(tiff));
    }

    private static byte[] BuildSampleTiffExif(bool littleEndian, bool includeGps)
    {
        // Build a complete TIFF EXIF block (IFD0 + ExifIFD + optional GPSIFD) in either LE or BE
        var ifd0 = new List<IfdEntrySpec>
        {
            AsciiEntry(0x010F, "Fujifilm"),
            AsciiEntry(0x0110, "X-T5"),
            ShortEntry(0x0112, 6, littleEndian), // Orientation: RightTop (90 CW)
            AsciiEntry(0x0132, "2026:05:10 14:30:00")
        };

        var exifIfd = new List<IfdEntrySpec>
        {
            RationalEntry(0x829A, 1, 250, littleEndian),     // ExposureTime 1/250 s
            RationalEntry(0x829D, 28, 10, littleEndian),     // FNumber f/2.8
            ShortEntry(0x8827, 400, littleEndian),           // ISO 400
            AsciiEntry(0x9003, "2026:05:10 14:30:00"),       // DateTimeOriginal
            RationalEntry(0x920A, 35, 1, littleEndian),      // FocalLength 35 mm
            AsciiEntry(0xA434, "XF 35mm F1.4 R")             // LensModel
        };

        var gpsIfd = includeGps
            ? new List<IfdEntrySpec>
            {
                new(0x0000, 1, 4, [2, 3, 0, 0]),
                AsciiEntry(0x0001, "N"),
                DmsRationalEntry(0x0002, 48, 51, 240000, littleEndian), // 48.856667 N
                AsciiEntry(0x0003, "E"),
                DmsRationalEntry(0x0004, 2, 21, 79200, littleEndian)    // 2.352200 E
            }
            : null;

        return SerializeTiff(littleEndian, ifd0, exifIfd, gpsIfd);
    }

    private static IfdEntrySpec AsciiEntry(ushort tag, string value)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(value + "\0");

        return new IfdEntrySpec(tag, 2, (uint)bytes.Length, bytes);
    }

    private static IfdEntrySpec ShortEntry(ushort tag, ushort value, bool littleEndian)
    {
        var bytes = new byte[2];

        if (littleEndian)
            BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
        else
            BinaryPrimitives.WriteUInt16BigEndian(bytes, value);

        return new IfdEntrySpec(tag, 3, 1, bytes);
    }

    private static IfdEntrySpec RationalEntry(ushort tag, uint num, uint den, bool littleEndian)
    {
        var bytes = new byte[8];
        
        if (littleEndian)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0, 4), num);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4, 4), den);
        }
        else
        {
            BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0, 4), num);
            BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(4, 4), den);
        }

        return new IfdEntrySpec(tag, 5, 1, bytes);
    }

    private static IfdEntrySpec DmsRationalEntry(ushort tag, uint deg, uint min, uint secScaled, bool littleEndian)
    {
        var bytes = new byte[24];
        
        WritePair(bytes.AsSpan(0, 8), deg, 1, littleEndian);
        WritePair(bytes.AsSpan(8, 8), min, 1, littleEndian);
        WritePair(bytes.AsSpan(16, 8), secScaled, 10000, littleEndian);
        
        return new IfdEntrySpec(tag, 5, 3, bytes);

        static void WritePair(Span<byte> dest, uint num, uint den, bool le)
        {
            if (le)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(dest[..4], num);
                BinaryPrimitives.WriteUInt32LittleEndian(dest[4..8], den);
            }
            else
            {
                BinaryPrimitives.WriteUInt32BigEndian(dest[..4], num);
                BinaryPrimitives.WriteUInt32BigEndian(dest[4..8], den);
            }
        }
    }

    private static byte[] SerializeTiff(
        bool littleEndian,
        List<IfdEntrySpec> ifd0,
        List<IfdEntrySpec>? exifIfd,
        List<IfdEntrySpec>? gpsIfd)
    {
        using var ms = new MemoryStream();
        Span<byte> header = stackalloc byte[8];
        header[0] = (byte)(littleEndian ? 'I' : 'M');
        header[1] = (byte)(littleEndian ? 'I' : 'M');
        
        WriteUInt16(header[2..4], 42, littleEndian);
        WriteUInt32(header[4..8], 8, littleEndian);
        ms.Write(header);

        int ifd0Count = ifd0.Count + (exifIfd is not null ? 1 : 0) + (gpsIfd is not null ? 1 : 0);
        long ifd0Pos = ms.Position;

        ms.Write(new byte[2 + (ifd0Count * 12) + 4]);

        if (exifIfd is not null)
        {
            var exifOffset = (uint)ms.Position;
            
            WriteIfd(ms, exifIfd, littleEndian);
            
            var ptr = new byte[4];
            
            WriteUInt32(ptr, exifOffset, littleEndian);
            ifd0.Add(new IfdEntrySpec(0x8769, 4, 1, ptr));
        }

        var gpsOffset = (uint)ms.Position;
        
        if (gpsIfd is not null)
        {
            WriteIfd(ms, gpsIfd, littleEndian);
            
            var ptr = new byte[4];
            
            WriteUInt32(ptr, gpsOffset, littleEndian);
            ifd0.Add(new IfdEntrySpec(0x8825, 4, 1, ptr));
        }

        WriteIfdAt(ms, ifd0Pos, ifd0, littleEndian);

        return ms.ToArray();
    }

    private static void WriteIfd(MemoryStream ms, List<IfdEntrySpec> entries, bool littleEndian)
    {
        long pos = ms.Position;
        
        ms.Write(new byte[2 + (entries.Count * 12) + 4]);
        WriteIfdAt(ms, pos, entries, littleEndian);
    }

    private static void WriteIfdAt(MemoryStream ms, long tablePos, List<IfdEntrySpec> entries, bool littleEndian)
    {
        entries.Sort((a, b) => a.Tag.CompareTo(b.Tag));
        
        var table = new byte[2 + entries.Count * 12 + 4];
        
        WriteUInt16(table.AsSpan(0, 2), (ushort)entries.Count, littleEndian);

        for (int i = 0; i < entries.Count; i++)
        {
            IfdEntrySpec e = entries[i];
            var slot = table.AsSpan(2 + (i * 12), 12);
            
            WriteUInt16(slot[..2], e.Tag, littleEndian);
            WriteUInt16(slot.Slice(2, 2), e.Type, littleEndian);
            WriteUInt32(slot.Slice(4, 4), e.Count, littleEndian);

            if (e.Data.Length <= 4)
            {
                e.Data.CopyTo(slot.Slice(8, 4));
            }
            else
            {
                ms.Seek(0, SeekOrigin.End);
                
                var offset = (uint)ms.Position;
                
                ms.Write(e.Data);
                WriteUInt32(slot.Slice(8, 4), offset, littleEndian);
            }
        }

        long end = ms.Length;

        ms.Seek(tablePos, SeekOrigin.Begin);
        ms.Write(table);
        ms.Seek(end, SeekOrigin.Begin);
    }

    private static void WriteUInt16(Span<byte> dest, ushort v, bool le)
    {
        if (le) BinaryPrimitives.WriteUInt16LittleEndian(dest, v);
        else BinaryPrimitives.WriteUInt16BigEndian(dest, v);
    }

    private static void WriteUInt32(Span<byte> dest, uint v, bool le)
    {
        if (le) BinaryPrimitives.WriteUInt32LittleEndian(dest, v);
        else BinaryPrimitives.WriteUInt32BigEndian(dest, v);
    }

    private sealed record IfdEntrySpec(ushort Tag, ushort Type, uint Count, byte[] Data);

    private sealed class FakeWebHostEnvironment(string contentRootPath) : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "Passerelle.Host.Tests";
        public string WebRootPath { get; set; } = contentRootPath;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
