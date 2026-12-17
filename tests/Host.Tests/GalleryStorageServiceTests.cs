using System.Text;
using Meziantou.Framework.Imaging;
using Meziantou.Framework.Imaging.Formats;
using Meziantou.Framework.Imaging.Metadata;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Passerelle.Domain.Entities;
using Passerelle.Host.Interfaces;
using Passerelle.Host.Services;

namespace Passerelle.Host.Tests;

public sealed class GalleryStorageServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly GalleryStorageService _service;

    public GalleryStorageServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"psrl-gallery-tests-{Guid.NewGuid():N}");

        Directory.CreateDirectory(_tempDir);

        IConfiguration config = TestHelpers.CreateConfiguration(("Gallery:StoragePath", _tempDir));
        IWebHostEnvironment env = TestHelpers.CreateWebHostEnvironment(_tempDir);
        _service = new GalleryStorageService(config, env);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public async Task ProcessUploadAsync_Photo_OriginalLocation_AutoOrientsAndStripsDerivatives()
    {
        ExifProfile exif = TestHelpers.CreateSampleExifProfile(littleEndian: true, includeGps: true);
        var xmp = new XmpProfile(new MetadataBlob(Encoding.UTF8.GetBytes("<x:xmpmeta/>")));

        // 800x600 with RightTop orientation (6) -> becomes 600x800 after AutoOrient
        byte[] jpegBytes = TestHelpers.CreateSampleImageBytes(
            width: 800,
            height: 600,
            new JpegEncoder { Quality = 90 },
            exif: exif,
            xmp: xmp,
            orientation: ExifOrientation.RightTop);

        IFormFile file = TestHelpers.CreateFormFile(jpegBytes, "sample.jpg", "image/jpeg");

        ProcessedGalleryUpload result = await _service.ProcessUploadAsync(
            file,
            GalleryItemType.Photo,
            GalleryLocationMode.Original,
            customLatitude: null,
            customLongitude: null);

        Assert.Equal(600, result.Width);
        Assert.Equal(800, result.Height);
        Assert.Equal("Fujifilm", result.CameraMake);
        Assert.Equal("X-T5", result.CameraModel);
        Assert.NotNull(result.Latitude);
        Assert.NotNull(result.Longitude);

        // Verify stored original retains GPS
        string originalPath = Path.Combine(_tempDir, result.StoredFileName);

        using (Image stored = await Image.LoadAsync(originalPath))
        {
            ExtractedExifMetadata storedExif = ExifMetadataHelper.Extract(stored.Metadata.ExifProfile);
            Assert.NotNull(storedExif.Latitude);
            Assert.NotNull(storedExif.Longitude);
        }

        // Verify WebP thumb & preview are resized and completely stripped of metadata
        string thumbPath = Path.Combine(_tempDir, result.ThumbnailFileName);

        using (Image thumb = await Image.LoadAsync(thumbPath))
        {
            Assert.True(thumb.Width <= 480 && thumb.Height <= 480);
            Assert.Equal(360, thumb.Width);
            Assert.Equal(480, thumb.Height);
            Assert.Null(thumb.Metadata.ExifProfile);
            Assert.Null(thumb.Metadata.XmpProfile);
            Assert.Null(thumb.Metadata.IccProfile);
        }

        string previewPath = Path.Combine(_tempDir, result.PreviewFileName);

        using (Image preview = await Image.LoadAsync(previewPath))
        {
            Assert.Equal(600, preview.Width);
            Assert.Equal(800, preview.Height);
            Assert.Null(preview.Metadata.ExifProfile);
            Assert.Null(preview.Metadata.XmpProfile);
        }
    }

    [Fact]
    public async Task ProcessUploadAsync_Photo_HiddenLocation_StripsGpsAndXmpFromOriginal()
    {
        ExifProfile exif = TestHelpers.CreateSampleExifProfile(littleEndian: false, includeGps: true);
        var xmp = new XmpProfile(new MetadataBlob(Encoding.UTF8.GetBytes("<x:xmpmeta/>")));

        byte[] jpegBytes = TestHelpers.CreateSampleImageBytes(
            width: 640,
            height: 480,
            new JpegEncoder { Quality = 90 },
            exif: exif,
            xmp: xmp);

        IFormFile file = TestHelpers.CreateFormFile(jpegBytes, "private.jpeg", "image/jpeg");

        ProcessedGalleryUpload result = await _service.ProcessUploadAsync(
            file,
            GalleryItemType.Photo,
            GalleryLocationMode.Hidden,
            customLatitude: null,
            customLongitude: null);

        Assert.Null(result.Latitude);
        Assert.Null(result.Longitude);
        Assert.Equal("Fujifilm", result.CameraMake);

        string originalPath = Path.Combine(_tempDir, result.StoredFileName);
        using Image stored = await Image.LoadAsync(originalPath);
        ExtractedExifMetadata storedExif = ExifMetadataHelper.Extract(stored.Metadata.ExifProfile);

        Assert.Null(storedExif.Latitude);
        Assert.Null(storedExif.Longitude);
        Assert.Equal("Fujifilm", storedExif.CameraMake);
        Assert.Null(stored.Metadata.XmpProfile);
    }

    [Fact]
    public async Task UpdateStoredFileLocationMetadataAsync_OverridesThenHidesGps()
    {
        ExifProfile exif = TestHelpers.CreateSampleExifProfile(littleEndian: true, includeGps: true);
        byte[] jpegBytes = TestHelpers.CreateSampleImageBytes(400, 300, new JpegEncoder(), exif: exif);
        IFormFile file = TestHelpers.CreateFormFile(jpegBytes, "update.jpg", "image/jpeg");

        ProcessedGalleryUpload uploaded = await _service.ProcessUploadAsync(
            file,
            GalleryItemType.Photo,
            GalleryLocationMode.Original,
            null,
            null);

        long? overriddenSize = await _service.UpdateStoredFileLocationMetadataAsync(
            uploaded.StoredFileName,
            GalleryItemType.Photo,
            GalleryLocationMode.Overridden,
            43.296482,
            5.36978);

        Assert.NotNull(overriddenSize);

        string originalPath = Path.Combine(_tempDir, uploaded.StoredFileName);
        using (Image updated = await Image.LoadAsync(originalPath))
        {
            ExtractedExifMetadata updatedExif = ExifMetadataHelper.Extract(updated.Metadata.ExifProfile);
            Assert.InRange(updatedExif.Latitude!.Value, 43.2964, 43.2966);
            Assert.InRange(updatedExif.Longitude!.Value, 5.3697, 5.3699);
        }

        long? hiddenSize = await _service.UpdateStoredFileLocationMetadataAsync(
            uploaded.StoredFileName,
            GalleryItemType.Photo,
            GalleryLocationMode.Hidden,
            null,
            null);

        Assert.NotNull(hiddenSize);

        using (Image hidden = await Image.LoadAsync(originalPath))
        {
            ExtractedExifMetadata hiddenExif = ExifMetadataHelper.Extract(hidden.Metadata.ExifProfile);

            Assert.Null(hiddenExif.Latitude);
            Assert.Null(hiddenExif.Longitude);
        }
    }

    [Theory]
    [InlineData(".png")]
    [InlineData(".webp")]
    [InlineData(".gif")]
    [InlineData(".bmp")]
    [InlineData(".tiff")]
    public async Task ProcessUploadAsync_SupportsAllConfiguredFormats(string extension)
    {
        ImageEncoder encoder = extension switch
        {
            ".png" => new PngEncoder(),
            ".webp" => new WebPEncoder { Compression = WebPCompression.Lossy, Quality = 85 },
            ".gif" => new GifEncoder(),
            ".bmp" => new BmpEncoder(),
            ".tiff" => new TiffEncoder(),
            _ => throw new ArgumentOutOfRangeException(nameof(extension))
        };

        byte[] bytes = TestHelpers.CreateSampleImageBytes(600, 400, encoder);
        IFormFile file = TestHelpers.CreateFormFile(bytes, $"drawing{extension}");

        ProcessedGalleryUpload result = await _service.ProcessUploadAsync(
            file,
            GalleryItemType.Drawing,
            GalleryLocationMode.Original,
            null,
            null);

        Assert.Equal(600, result.Width);
        Assert.Equal(400, result.Height);
        Assert.Null(result.CameraMake);
        Assert.Null(result.Latitude);
        Assert.True(File.Exists(Path.Combine(_tempDir, result.StoredFileName)));
        Assert.True(File.Exists(Path.Combine(_tempDir, result.ThumbnailFileName)));
        Assert.True(File.Exists(Path.Combine(_tempDir, result.PreviewFileName)));
    }

    [Fact]
    public async Task ProcessUploadAsync_ThrowsImageException_WhenFileIsCorrupt()
    {
        IFormFile corrupt = TestHelpers.CreateFormFile("not-an-image"u8.ToArray(), "bad.jpg", "image/jpeg");

        await Assert.ThrowsAnyAsync<ImageException>(() =>
            _service.ProcessUploadAsync(corrupt, GalleryItemType.Photo, GalleryLocationMode.Hidden, null, null));
    }
}
