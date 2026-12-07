using Meziantou.Framework.Imaging.Metadata;
using NodaTime;
using Passerelle.Host.Services;

namespace Passerelle.Host.Tests;

public sealed class ExifMetadataHelperTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Extract_ReadsCameraExposureDateAndGps_ForBothEndiannesses(bool littleEndian)
    {
        ExifProfile profile = TestHelpers.CreateSampleExifProfile(littleEndian, includeGps: true);

        ExtractedExifMetadata result = ExifMetadataHelper.Extract(profile);

        Assert.Equal("Fujifilm", result.CameraMake);
        Assert.Equal("X-T5", result.CameraModel);
        Assert.Equal("XF 35mm F1.4 R", result.LensModel);
        Assert.Equal("35 mm", result.FocalLength);
        Assert.Equal("f/2.8", result.Aperture);
        Assert.Equal("1/250 s", result.ShutterSpeed);
        Assert.Equal(400, result.Iso);
        Assert.Equal(Instant.FromUtc(2026, 5, 10, 14, 30, 0), result.TakenAt);
        Assert.NotNull(result.Latitude);
        Assert.NotNull(result.Longitude);
        Assert.InRange(result.Latitude!.Value, 48.8566, 48.8567);
        Assert.InRange(result.Longitude!.Value, 2.3521, 2.3523);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RemoveGps_StripsGpsWhilePreservingCameraMetadata(bool littleEndian)
    {
        ExifProfile original = TestHelpers.CreateSampleExifProfile(littleEndian, includeGps: true);

        ExifProfile? stripped = ExifMetadataHelper.RemoveGps(original);

        Assert.NotNull(stripped);
        ExtractedExifMetadata extracted = ExifMetadataHelper.Extract(stripped);
        Assert.Null(extracted.Latitude);
        Assert.Null(extracted.Longitude);
        Assert.Equal("Fujifilm", extracted.CameraMake);
        Assert.Equal("X-T5", extracted.CameraModel);
        Assert.Equal("XF 35mm F1.4 R", extracted.LensModel);
        Assert.Equal("35 mm", extracted.FocalLength);
        Assert.Equal("f/2.8", extracted.Aperture);
        Assert.Equal("1/250 s", extracted.ShutterSpeed);
        Assert.Equal(400, extracted.Iso);
    }

    [Fact]
    public void SetGps_CreatesProfileWhenNull_AndHandlesSouthernWesternCoordinates()
    {
        ExifProfile? updated = ExifMetadataHelper.SetGps(null, -33.86882, -151.209296);

        Assert.NotNull(updated);
        ExtractedExifMetadata extracted = ExifMetadataHelper.Extract(updated);
        Assert.NotNull(extracted.Latitude);
        Assert.NotNull(extracted.Longitude);
        Assert.InRange(extracted.Latitude!.Value, -33.8689, -33.8688);
        Assert.InRange(extracted.Longitude!.Value, -151.2094, -151.2092);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SetGps_OverridesExistingGpsAndPreservesCameraTags(bool littleEndian)
    {
        ExifProfile original = TestHelpers.CreateSampleExifProfile(littleEndian, includeGps: true);

        ExifProfile? updated = ExifMetadataHelper.SetGps(original, 45.764043, 4.835659);

        Assert.NotNull(updated);
        ExtractedExifMetadata extracted = ExifMetadataHelper.Extract(updated);
        Assert.Equal("Fujifilm", extracted.CameraMake);
        Assert.Equal("X-T5", extracted.CameraModel);
        Assert.InRange(extracted.Latitude!.Value, 45.7640, 45.7641);
        Assert.InRange(extracted.Longitude!.Value, 4.8356, 4.8357);
    }

    [Fact]
    public void Extract_And_RemoveGps_HandleCorruptPayloadGracefully()
    {
        var corrupt = new ExifProfile(new MetadataBlob([1, 2, 3, 4, 5]));

        ExtractedExifMetadata extracted = ExifMetadataHelper.Extract(corrupt);
        ExifProfile? removed = ExifMetadataHelper.RemoveGps(corrupt);

        Assert.Null(extracted.CameraMake);
        Assert.Null(extracted.Latitude);
        Assert.Null(removed);
    }

    [Fact]
    public void Extract_ReadsMetadataDirectlyFromJpegStream()
    {
        ExifProfile profile = TestHelpers.CreateSampleExifProfile(littleEndian: true, includeGps: true);
        byte[] jpegBytes = TestHelpers.CreateSampleImageBytes(
            120,
            80,
            new Meziantou.Framework.Imaging.Formats.JpegEncoder { Quality = 90 },
            exif: profile);

        using var ms = new MemoryStream(jpegBytes);
        ExtractedExifMetadata extracted = ExifMetadataHelper.Extract(ms);

        Assert.Equal("Fujifilm", extracted.CameraMake);
        Assert.Equal("X-T5", extracted.CameraModel);
        Assert.Equal("XF 35mm F1.4 R", extracted.LensModel);
        Assert.Equal("35 mm", extracted.FocalLength);
        Assert.Equal("f/2.8", extracted.Aperture);
        Assert.Equal("1/250 s", extracted.ShutterSpeed);
        Assert.Equal(400, extracted.Iso);
        Assert.NotNull(extracted.Latitude);
        Assert.NotNull(extracted.Longitude);
    }
}
