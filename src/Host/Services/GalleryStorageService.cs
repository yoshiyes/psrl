using Meziantou.Framework.Imaging;
using Meziantou.Framework.Imaging.Formats;
using Meziantou.Framework.Imaging.Metadata;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Passerelle.Domain.Entities;
using Passerelle.Host.Interfaces;

namespace Passerelle.Host.Services;

public sealed class GalleryStorageService : IGalleryStorageService
{
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp", ".tiff", ".tif"
    };

    private static readonly FileExtensionContentTypeProvider ContentTypeProvider = new();

    private const int ThumbnailMaxDimension = 480;
    private const int PreviewMaxDimension = 1600;

    private readonly string _storageRoot;

    public GalleryStorageService(IConfiguration configuration, IWebHostEnvironment environment)
    {
        string configuredPath = configuration["Gallery:StoragePath"] ?? "data/gallery";
        _storageRoot = Path.IsPathRooted(configuredPath)
            ? configuredPath
            : Path.GetFullPath(Path.Combine(environment.ContentRootPath, configuredPath));

        Directory.CreateDirectory(_storageRoot);
    }

    public bool IsSupportedImage(IFormFile file)
    {
        if (file.Length <= 0)
            return false;

        string ext = Path.GetExtension(file.FileName);
        return !string.IsNullOrWhiteSpace(ext) && AllowedExtensions.Contains(ext);
    }

    public async Task<ProcessedGalleryUpload> ProcessUploadAsync(
        IFormFile file,
        GalleryItemType type,
        GalleryLocationMode locationMode,
        double? customLatitude,
        double? customLongitude,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(_storageRoot);

        string fileId = Guid.NewGuid().ToString("N");
        string ext = NormalizeExtension(Path.GetExtension(file.FileName));
        string storedFileName = $"{fileId}{ext}";
        string thumbnailFileName = $"{fileId}_thumb.webp";
        string previewFileName = $"{fileId}_preview.webp";

        string storedPath = Path.Combine(_storageRoot, storedFileName);
        string thumbPath = Path.Combine(_storageRoot, thumbnailFileName);
        string previewPath = Path.Combine(_storageRoot, previewFileName);

        await using Stream inputStream = file.OpenReadStream();
        ExtractedExifMetadata exif;
        
        if (inputStream.CanSeek)
        {
            exif = ExifMetadataHelper.Extract(inputStream);
            inputStream.Position = 0;
        }
        else
        {
            await using Stream metadataStream = file.OpenReadStream();
            exif = ExifMetadataHelper.Extract(metadataStream);
        }

        using Image image = await Image.LoadAsync(inputStream, options: null, cancellationToken);

        double? finalLatitude = null;
        double? finalLongitude = null;

        if (type == GalleryItemType.Photo)
        {
            switch (locationMode)
            {
                case GalleryLocationMode.Original:
                    finalLatitude = exif.Latitude;
                    finalLongitude = exif.Longitude;
                    break;
                case GalleryLocationMode.Overridden:
                    finalLatitude = customLatitude;
                    finalLongitude = customLongitude;
                    image.Metadata.ExifProfile = ExifMetadataHelper.SetGps(
                        image.Metadata.ExifProfile,
                        finalLatitude,
                        finalLongitude);
                    image.Metadata.XmpProfile = null;
                    break;
                case GalleryLocationMode.Hidden:
                    image.Metadata.ExifProfile = ExifMetadataHelper.RemoveGps(image.Metadata.ExifProfile);
                    image.Metadata.XmpProfile = null;
                    break;
            }
        }
        else
        {
            image.Metadata.ExifProfile = ExifMetadataHelper.RemoveGps(image.Metadata.ExifProfile);
            image.Metadata.XmpProfile = null;
        }

        // Normalize orientation before measuring and generating derivatives
        image.AutoOrient(cancellationToken);
        int width = image.Width;
        int height = image.Height;

        // Save sanitized/updated original image
        await image.SaveAsync(storedPath, GetOriginalEncoder(ext), cancellationToken);
        long savedSize = new FileInfo(storedPath).Length;

        // Generate lightweight WebP thumbnail (max 480px, stripped metadata)
        await SaveWebpDerivativeAsync(image, thumbPath, ThumbnailMaxDimension, quality: 80, cancellationToken);

        // Generate lightweight WebP preview (max 1600px, stripped metadata)
        await SaveWebpDerivativeAsync(image, previewPath, PreviewMaxDimension, quality: 85, cancellationToken);

        string contentType = ContentTypeProvider.TryGetContentType(storedFileName, out string? resolvedType)
            ? resolvedType
            : "image/jpeg";

        return new ProcessedGalleryUpload(
            OriginalFileName: ExifMetadataHelper.CleanExifString(Path.GetFileName(file.FileName), 260) ?? storedFileName,
            StoredFileName: storedFileName,
            ThumbnailFileName: thumbnailFileName,
            PreviewFileName: previewFileName,
            ContentType: contentType,
            FileSizeBytes: savedSize,
            Width: width,
            Height: height,
            CameraMake: type == GalleryItemType.Photo ? exif.CameraMake : null,
            CameraModel: type == GalleryItemType.Photo ? exif.CameraModel : null,
            LensModel: type == GalleryItemType.Photo ? exif.LensModel : null,
            FocalLength: type == GalleryItemType.Photo ? exif.FocalLength : null,
            Aperture: type == GalleryItemType.Photo ? exif.Aperture : null,
            ShutterSpeed: type == GalleryItemType.Photo ? exif.ShutterSpeed : null,
            Iso: type == GalleryItemType.Photo ? exif.Iso : null,
            TakenAt: type == GalleryItemType.Photo ? exif.TakenAt : null,
            Latitude: finalLatitude,
            Longitude: finalLongitude);
    }

    public async Task<long?> UpdateStoredFileLocationMetadataAsync(
        string storedFileName,
        GalleryItemType type,
        GalleryLocationMode locationMode,
        double? latitude,
        double? longitude,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(storedFileName))
            return null;

        string safeName = Path.GetFileName(storedFileName);
        string storedPath = Path.Combine(_storageRoot, safeName);

        if (!File.Exists(storedPath))
            return null;

        using Image image = await Image.LoadAsync(storedPath, options: null, cancellationToken);

        if (type != GalleryItemType.Photo || locationMode == GalleryLocationMode.Hidden)
        {
            image.Metadata.ExifProfile = ExifMetadataHelper.RemoveGps(image.Metadata.ExifProfile);
            image.Metadata.XmpProfile = null;
        }
        else if (locationMode == GalleryLocationMode.Overridden)
        {
            image.Metadata.ExifProfile = ExifMetadataHelper.SetGps(image.Metadata.ExifProfile, latitude, longitude);
            image.Metadata.XmpProfile = null;
        }

        string ext = NormalizeExtension(Path.GetExtension(safeName));
        await image.SaveAsync(storedPath, GetOriginalEncoder(ext), cancellationToken);

        return new FileInfo(storedPath).Length;
    }

    public (string? FilePath, string ContentType, string? DownloadFileName) ResolveMediaFile(
        GalleryItem item,
        string variant)
    {
        string normalizedVariant = variant.Trim().ToLowerInvariant();
        string fileName = normalizedVariant switch
        {
            "thumb" => item.ThumbnailFileName,
            "preview" => item.PreviewFileName,
            "original" => item.StoredFileName,
            _ => item.PreviewFileName
        };

        string safeName = Path.GetFileName(fileName);
        string fullPath = Path.Combine(_storageRoot, safeName);

        if (!File.Exists(fullPath))
            return (null, "application/octet-stream", null);

        if (normalizedVariant == "original")
        {
            string downloadName = string.IsNullOrWhiteSpace(item.OriginalFileName)
                ? safeName
                : item.OriginalFileName;
            return (fullPath, item.ContentType, downloadName);
        }

        return (fullPath, "image/webp", null);
    }

    public void DeleteFiles(string? storedFileName, string? thumbnailFileName, string? previewFileName)
    {
        DeleteSingleFile(storedFileName);
        DeleteSingleFile(thumbnailFileName);
        DeleteSingleFile(previewFileName);
    }

    private void DeleteSingleFile(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return;

        try
        {
            string safeName = Path.GetFileName(fileName);
            string fullPath = Path.Combine(_storageRoot, safeName);
            if (File.Exists(fullPath))
                File.Delete(fullPath);
        }
        catch
        {
            // Ignore file deletion errors
        }
    }

    private static async Task SaveWebpDerivativeAsync(
        Image source,
        string outputPath,
        int maxDimension,
        int quality,
        CancellationToken cancellationToken)
    {
        using Image derivative = source.PixelFormat is PixelFormat.Cmyk32 or PixelFormat.Cmyk64
            ? source.CloneAs<Rgba32>()
            : source.Clone();

        if (derivative.Width > maxDimension || derivative.Height > maxDimension)
        {
            derivative.Resize(
                new ResizeOptions(maxDimension, maxDimension)
                {
                    Mode = ResizeMode.Contain,
                    AllowUpscaling = false
                },
                cancellationToken);
        }

        if (derivative.Metadata.IccProfile is { ColorSpace: IccProfileColorSpace.Rgb })
        {
            derivative.ConvertColorProfile(IccProfile.Srgb, cancellationToken: cancellationToken);
        }

        StripAllMetadata(derivative);

        await derivative.SaveAsync(
            outputPath,
            new WebPEncoder
            {
                Compression = WebPCompression.Lossy,
                Quality = quality,
                AllowBitDepthReduction = true,
                MetadataHandling = MetadataHandling.Strip
            },
            cancellationToken);
    }

    private static void StripAllMetadata(Image image)
    {
        image.Metadata.ExifProfile = null;
        image.Metadata.IccProfile = null;
        image.Metadata.XmpProfile = null;
        image.Metadata.TextEntries.Clear();
    }

    private static ImageEncoder GetOriginalEncoder(string ext) => ext.ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => new JpegEncoder
        {
            Quality = 92,
            AllowBitDepthReduction = true,
            MetadataHandling = MetadataHandling.DiscardUnsupported
        },
        ".png" => new PngEncoder
        {
            MetadataHandling = MetadataHandling.DiscardUnsupported
        },
        ".webp" => new WebPEncoder
        {
            Compression = WebPCompression.Lossy,
            Quality = 90,
            AllowBitDepthReduction = true,
            MetadataHandling = MetadataHandling.DiscardUnsupported
        },
        ".gif" => new GifEncoder
        {
            MetadataHandling = MetadataHandling.DiscardUnsupported
        },
        ".bmp" => new BmpEncoder
        {
            AllowBitDepthReduction = true,
            AllowColorReduction = true,
            MetadataHandling = MetadataHandling.DiscardUnsupported
        },
        ".tiff" or ".tif" => new TiffEncoder
        {
            MetadataHandling = MetadataHandling.DiscardUnsupported
        },
        _ => new JpegEncoder
        {
            Quality = 92,
            AllowBitDepthReduction = true,
            MetadataHandling = MetadataHandling.DiscardUnsupported
        }
    };

    private static string NormalizeExtension(string ext)
    {
        if (string.IsNullOrWhiteSpace(ext) || !AllowedExtensions.Contains(ext))
            return ".jpg";

        return ext.ToLowerInvariant();
    }
}
