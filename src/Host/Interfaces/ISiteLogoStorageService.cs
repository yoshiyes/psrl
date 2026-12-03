using Microsoft.AspNetCore.Http;

namespace Passerelle.Host.Interfaces;

public interface ISiteLogoStorageService
{
    bool IsSupportedExtension(IFormFile file);
    bool IsWithinSizeLimit(IFormFile file);
    Task<string?> SaveLogoAsync(IFormFile file, CancellationToken cancellationToken = default);
    (string? FilePath, string ContentType) ResolveLogoFile(string? fileName);
    void DeleteLogoFile(string? fileName);
}
