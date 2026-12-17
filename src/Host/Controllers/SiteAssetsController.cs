using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Passerelle.Domain.Entities;
using Passerelle.Host.Interfaces;
using Passerelle.Host.Options;

namespace Passerelle.Host.Controllers;

[Route("site")]
public sealed class SiteAssetsController(
    ISiteSettingsService siteSettingsService,
    ISiteLogoStorageService logoStorageService,
    IOptions<CacheOptions> cacheOptions) : Controller
{
    [HttpGet("logo")]
    public async Task<IActionResult> Logo(CancellationToken cancellationToken = default)
    {
        SiteSettings settings = await siteSettingsService.GetAsync(cancellationToken);
        (string? filePath, string contentType) = logoStorageService.ResolveLogoFile(settings.LogoFileName);

        if (filePath is null)
            return NotFound();

        Response.Headers.CacheControl = cacheOptions.Value.GetMediaCacheControlHeader();
        Response.Headers.XContentTypeOptions = "nosniff";

        return PhysicalFile(filePath, contentType);
    }
}
