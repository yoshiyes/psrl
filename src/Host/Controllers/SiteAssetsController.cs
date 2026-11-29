using Microsoft.AspNetCore.Mvc;
using Passerelle.Domain.Entities;
using Passerelle.Host.Interfaces;

namespace Passerelle.Host.Controllers;

[Route("site")]
public sealed class SiteAssetsController(
    ISiteSettingsService siteSettingsService,
    ISiteLogoStorageService logoStorageService) : Controller
{
    [HttpGet("logo")]
    public async Task<IActionResult> Logo(CancellationToken cancellationToken = default)
    {
        SiteSettings settings = await siteSettingsService.GetAsync(cancellationToken);
        (string? filePath, string contentType) = logoStorageService.ResolveLogoFile(settings.LogoFileName);

        if (filePath is null)
            return NotFound();

        Response.Headers.CacheControl = "public, max-age=86400";
        Response.Headers.XContentTypeOptions = "nosniff";

        return PhysicalFile(filePath, contentType);
    }
}
