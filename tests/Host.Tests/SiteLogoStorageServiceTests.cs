using System.Text;
using Meziantou.Framework.Imaging;
using Meziantou.Framework.Imaging.Formats;
using Meziantou.Framework.Imaging.Metadata;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Passerelle.Host.Services;

namespace Passerelle.Host.Tests;

public sealed class SiteLogoStorageServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SiteLogoStorageService _service;

    public SiteLogoStorageServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"psrl-logo-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);

        IConfiguration config = TestHelpers.CreateConfiguration(("Site:LogoStoragePath", _tempDir));
        IWebHostEnvironment env = TestHelpers.CreateWebHostEnvironment(_tempDir);
        _service = new SiteLogoStorageService(config, env);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public async Task SaveLogoAsync_ResizesRasterLogoAndStripsMetadata()
    {
        ExifProfile exif = TestHelpers.CreateSampleExifProfile(littleEndian: true, includeGps: true);
        byte[] pngBytes = TestHelpers.CreateSampleImageBytes(512, 256, new PngEncoder(), exif: exif);
        IFormFile file = TestHelpers.CreateFormFile(pngBytes, "logo.png", "image/png");

        string? savedName = await _service.SaveLogoAsync(file);

        Assert.NotNull(savedName);
        Assert.EndsWith(".webp", savedName, StringComparison.Ordinal);

        string fullPath = Path.Combine(_tempDir, savedName);
        using Image logo = await Image.LoadAsync(fullPath);

        Assert.Equal(256, logo.Width);
        Assert.Equal(128, logo.Height);
        Assert.Null(logo.Metadata.ExifProfile);
        Assert.Null(logo.Metadata.XmpProfile);
        Assert.Null(logo.Metadata.IccProfile);
    }

    [Fact]
    public async Task SaveLogoAsync_ReturnsNullForCorruptRasterFile()
    {
        IFormFile bad = TestHelpers.CreateFormFile("corrupt"u8.ToArray(), "logo.png", "image/png");

        string? savedName = await _service.SaveLogoAsync(bad);

        Assert.Null(savedName);
    }

    [Fact]
    public async Task SaveLogoAsync_SanitizesSvgScriptsAndEventHandlers()
    {
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 10 10" onload="alert(1)">
                <script>alert(1)</script>
                <circle cx="5" cy="5" r="4" onclick="alert(2)" />
            </svg>
            """;

        IFormFile file = TestHelpers.CreateFormFile(Encoding.UTF8.GetBytes(svg), "logo.svg", "image/svg+xml");

        string? savedName = await _service.SaveLogoAsync(file);

        Assert.NotNull(savedName);
        Assert.EndsWith(".svg", savedName, StringComparison.Ordinal);

        string savedContent = await File.ReadAllTextAsync(Path.Combine(_tempDir, savedName));

        Assert.DoesNotContain("<script", savedContent, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onload", savedContent, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onclick", savedContent, StringComparison.OrdinalIgnoreCase);
    }
}
