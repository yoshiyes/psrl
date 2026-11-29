using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Passerelle.Domain.Entities;
using Passerelle.Host.Data;
using Passerelle.Host.Interfaces;
using Passerelle.Host.Options;

namespace Passerelle.Host.Services;

public sealed class SiteSettingsService(
    ApplicationDbContext db,
    IMemoryCache cache,
    IOptions<CacheOptions> cacheOptions) : ISiteSettingsService
{
    private const string CacheKey = "Passerelle:SiteSettings";

    public async Task<SiteSettings> GetAsync(CancellationToken cancellationToken = default)
    {
        int cacheMinutes = cacheOptions.Value.SiteSettingsMinutes;

        if (cacheMinutes > 0 &&
            cache.TryGetValue(CacheKey, out SiteSettings? cached) &&
            cached is not null)
        {
            return cached;
        }

        SiteSettings? settings = await db.SiteSettings
            .AsNoTracking()
            .OrderBy(s => s.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (settings is null)
        {
            settings = new SiteSettings
            {
                IsGalleryEnabled = true,
                ShowFooterCredit = true
            };
            db.SiteSettings.Add(settings);
            await db.SaveChangesAsync(cancellationToken);
        }

        if (string.IsNullOrWhiteSpace(settings.SiteName))
            settings.SiteName = SiteSettings.DefaultSiteName;

        if (cacheMinutes > 0)
            cache.Set(CacheKey, settings, TimeSpan.FromMinutes(cacheMinutes));

        return settings;
    }

    public async Task<bool> IsGalleryEnabledAsync(CancellationToken cancellationToken = default)
    {
        SiteSettings settings = await GetAsync(cancellationToken);
        return settings.IsGalleryEnabled;
    }
    
    public async Task UpdateAsync(SiteSettingsUpdateModel model, CancellationToken cancellationToken = default)
    {
        SiteSettings? settings = await db.SiteSettings
            .OrderBy(s => s.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        string normalizedSiteName = string.IsNullOrWhiteSpace(model.SiteName)
            ? SiteSettings.DefaultSiteName
            : model.SiteName.Trim();

        string? normalizedFooterLeftText = string.IsNullOrWhiteSpace(model.FooterLeftText)
            ? null
            : model.FooterLeftText.Trim();

        string? normalizedCreditName = string.IsNullOrWhiteSpace(model.FooterCreditName)
            ? null
            : model.FooterCreditName.Trim();

        string? normalizedCreditUrl = string.IsNullOrWhiteSpace(model.FooterCreditUrl)
            ? null
            : model.FooterCreditUrl.Trim();

        if (settings is null)
        {
            settings = new SiteSettings
            {
                IsGalleryEnabled = model.IsGalleryEnabled,
                SiteName = normalizedSiteName,
                LogoFileName = model.LogoFileName,
                FooterLeftText = normalizedFooterLeftText,
                ShowFooterCredit = model.ShowFooterCredit,
                FooterCreditName = normalizedCreditName,
                FooterCreditUrl = normalizedCreditUrl
            };
            db.SiteSettings.Add(settings);
        }
        else
        {
            settings.IsGalleryEnabled = model.IsGalleryEnabled;
            settings.SiteName = normalizedSiteName;
            settings.LogoFileName = model.LogoFileName;
            settings.FooterLeftText = normalizedFooterLeftText;
            settings.ShowFooterCredit = model.ShowFooterCredit;
            settings.FooterCreditName = normalizedCreditName;
            settings.FooterCreditUrl = normalizedCreditUrl;
        }

        await db.SaveChangesAsync(cancellationToken);
        cache.Remove(CacheKey);
    }
}