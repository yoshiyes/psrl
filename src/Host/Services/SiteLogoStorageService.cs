using System.Text;
using System.Xml;
using System.Xml.Linq;
using Passerelle.Host.Interfaces;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.Processing;

namespace Passerelle.Host.Services;

public sealed class SiteLogoStorageService : ISiteLogoStorageService
{
    private const int LogoMaxDimension = 256;
    private const long MaxLogoFileSizeBytes = 2 * 1024 * 1024;

    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".svg"
    };

    private static readonly HashSet<string> ForbiddenSvgElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "foreignObject", "iframe", "object", "embed", "meta", "link"
    };

    private readonly string _storageRoot;

    public SiteLogoStorageService(IConfiguration configuration, IWebHostEnvironment environment)
    {
        string configuredPath = configuration["Site:LogoStoragePath"] ?? "data/branding";
        _storageRoot = Path.IsPathRooted(configuredPath)
            ? configuredPath
            : Path.GetFullPath(Path.Combine(environment.ContentRootPath, configuredPath));

        Directory.CreateDirectory(_storageRoot);
    }

    public bool IsSupportedExtension(IFormFile file)
    {
        if (file.Length <= 0)
            return false;

        string ext = Path.GetExtension(file.FileName);
        return !string.IsNullOrWhiteSpace(ext) && AllowedExtensions.Contains(ext);
    }

    public bool IsWithinSizeLimit(IFormFile file)
    {
        return file.Length is > 0 and <= MaxLogoFileSizeBytes;
    }

    public async Task<string?> SaveLogoAsync(IFormFile file, CancellationToken cancellationToken = default)
    {
        if (!IsSupportedExtension(file) || !IsWithinSizeLimit(file))
            return null;

        Directory.CreateDirectory(_storageRoot);

        string ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        var fileId = Guid.NewGuid().ToString("N");

        if (ext == ".svg")
        {
            string? sanitizedSvg = await ReadAndSanitizeSvgAsync(file, cancellationToken);
            
            if (sanitizedSvg is null)
                return null;

            var svgFileName = $"logo_{fileId}.svg";
            string svgPath = Path.Combine(_storageRoot, svgFileName);
            
            await File.WriteAllTextAsync(svgPath, sanitizedSvg, Encoding.UTF8, cancellationToken);
            
            return svgFileName;
        }

        try
        {
            await using Stream inputStream = file.OpenReadStream();
            using Image image = await Image.LoadAsync(inputStream, cancellationToken);

            image.Mutate(ctx =>
            {
                ctx.AutoOrient();
                if (image.Width > LogoMaxDimension || image.Height > LogoMaxDimension)
                    ctx.Resize(new ResizeOptions
                    {
                        Size = new Size(LogoMaxDimension, LogoMaxDimension),
                        Mode = ResizeMode.Max
                    });
            });

            image.Metadata.ExifProfile = null;
            image.Metadata.IccProfile = null;
            image.Metadata.XmpProfile = null;
            image.Metadata.IptcProfile = null;

            var webpFileName = $"logo_{fileId}.webp";
            string webpPath = Path.Combine(_storageRoot, webpFileName);
            
            await image.SaveAsWebpAsync(webpPath, new WebpEncoder { Quality = 90 }, cancellationToken);
            
            return webpFileName;
        }
        catch (Exception ex) when (ex is UnknownImageFormatException or InvalidImageContentException)
        {
            return null;
        }
    }

    public (string? FilePath, string ContentType) ResolveLogoFile(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return (null, "application/octet-stream");

        string safeName = Path.GetFileName(fileName);
        string fullPath = Path.Combine(_storageRoot, safeName);

        if (!File.Exists(fullPath))
            return (null, "application/octet-stream");

        string ext = Path.GetExtension(safeName).ToLowerInvariant();
        string contentType = ext switch
        {
            ".svg" => "image/svg+xml",
            ".webp" => "image/webp",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            _ => "application/octet-stream"
        };

        return (fullPath, contentType);
    }

    public void DeleteLogoFile(string? fileName)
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

    private static async Task<string?> ReadAndSanitizeSvgAsync(IFormFile file, CancellationToken cancellationToken)
    {
        try
        {
            await using Stream stream = file.OpenReadStream();
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                Async = true,
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null
            });

            XDocument doc = await XDocument.LoadAsync(reader, LoadOptions.None, cancellationToken);
            
            if (doc.Root is null || !string.Equals(doc.Root.Name.LocalName, "svg", StringComparison.OrdinalIgnoreCase))
                return null;

            SanitizeSvgElement(doc.Root);
            
            return doc.ToString(SaveOptions.DisableFormatting);
        }
        catch (Exception ex) when (ex is XmlException or InvalidOperationException)
        {
            return null;
        }
    }

    private static void SanitizeSvgElement(XElement element)
    {
        var children = element.Elements().ToList();
        
        foreach (XElement child in children)
        {
            if (ForbiddenSvgElements.Contains(child.Name.LocalName))
            {
                child.Remove();
                continue;
            }

            SanitizeSvgElement(child);
        }

        var attributes = element.Attributes().ToList();
        
        foreach (XAttribute attr in attributes)
        {
            string name = attr.Name.LocalName;
            
            if (name.StartsWith("on", StringComparison.OrdinalIgnoreCase))
            {
                attr.Remove();
                continue;
            }

            if (!string.Equals(name, "href", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(name, "src", StringComparison.OrdinalIgnoreCase)) continue;
            
            string val = attr.Value.Trim();
            
            if (!val.StartsWith('#'))
                attr.Remove();
        }
    }
}