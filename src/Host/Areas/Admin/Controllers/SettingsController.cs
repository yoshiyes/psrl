using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Primitives;
using Passerelle.Domain.Entities;
using Passerelle.Host.Interfaces;
using Passerelle.Host.ViewModels;

namespace Passerelle.Host.Areas.Admin.Controllers;

[Area("Admin")]
[Route("admin/settings")]
[Authorize(Roles = "Admin")]
public sealed class SettingsController(
    ISiteSettingsService siteSettingsService,
    ISiteLogoStorageService logoStorageService,
    IStringLocalizer<SharedResource> localizer) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(bool saved = false, CancellationToken cancellationToken = default)
    {
        SiteSettings settings = await siteSettingsService.GetAsync(cancellationToken);

        return View(new AdminSettingsViewModel
        {
            IsGalleryEnabled = settings.IsGalleryEnabled,
            SiteName = settings.SiteName,
            CurrentLogoFileName = settings.LogoFileName,
            FooterLeftText = settings.FooterLeftText,
            ShowFooterCredit = settings.ShowFooterCredit,
            FooterCreditName = settings.FooterCreditName,
            FooterCreditUrl = settings.FooterCreditUrl,
            Saved = saved
        });
    }

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Index(AdminSettingsViewModel model, CancellationToken cancellationToken = default)
    {
        SiteSettings currentSettings = await siteSettingsService.GetAsync(cancellationToken);
        model.CurrentLogoFileName = currentSettings.LogoFileName;

        if (!string.IsNullOrWhiteSpace(model.FooterCreditUrl))
        {
            string trimmedUrl = model.FooterCreditUrl.Trim();
            if (!Uri.TryCreate(trimmedUrl, UriKind.Absolute, out Uri? parsedUri) ||
                (parsedUri.Scheme != Uri.UriSchemeHttp && parsedUri.Scheme != Uri.UriSchemeHttps))
            {
                ModelState.AddModelError(nameof(model.FooterCreditUrl), localizer["Validation_FooterCreditUrl_Invalid"]);
            }
        }

        if (model.LogoFile is { Length: > 0 })
        {
            if (!logoStorageService.IsWithinSizeLimit(model.LogoFile))
            {
                ModelState.AddModelError(nameof(model.LogoFile), localizer["Validation_LogoFile_TooLarge"]);
            }
            else if (!logoStorageService.IsSupportedExtension(model.LogoFile))
            {
                ModelState.AddModelError(nameof(model.LogoFile), localizer["Validation_LogoFile_Invalid"]);
            }
        }

        if (!ModelState.IsValid)
            return View(model);

        string? nextLogoFileName = currentSettings.LogoFileName;

        if (model.LogoFile is { Length: > 0 })
        {
            string? savedLogoFileName = await logoStorageService.SaveLogoAsync(model.LogoFile, cancellationToken);
            if (savedLogoFileName is null)
            {
                ModelState.AddModelError(nameof(model.LogoFile), localizer["Validation_LogoFile_Invalid"]);
                return View(model);
            }

            if (!string.IsNullOrWhiteSpace(currentSettings.LogoFileName))
                logoStorageService.DeleteLogoFile(currentSettings.LogoFileName);

            nextLogoFileName = savedLogoFileName;
        }
        else if (model.RemoveLogo)
        {
            if (!string.IsNullOrWhiteSpace(currentSettings.LogoFileName))
                logoStorageService.DeleteLogoFile(currentSettings.LogoFileName);

            nextLogoFileName = null;
        }

        await siteSettingsService.UpdateAsync(
            new SiteSettingsUpdateModel(
                IsGalleryEnabled: model.IsGalleryEnabled,
                SiteName: model.SiteName,
                LogoFileName: nextLogoFileName,
                FooterLeftText: model.FooterLeftText,
                ShowFooterCredit: model.ShowFooterCredit,
                FooterCreditName: model.FooterCreditName,
                FooterCreditUrl: model.FooterCreditUrl),
            cancellationToken);

        if (!Request.Headers.TryGetValue("HX-Request", out StringValues isHtmx) || isHtmx != "true")
            return RedirectToAction(nameof(Index), new { saved = true });
        
        Response.Headers["HX-Redirect"] = "/admin/settings?saved=true";

        return Content(string.Empty);

    }
}
