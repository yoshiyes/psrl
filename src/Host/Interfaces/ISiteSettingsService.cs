using Passerelle.Domain.Entities;

namespace Passerelle.Host.Interfaces;

public sealed record SiteSettingsUpdateModel(
    bool IsGalleryEnabled,
    string SiteName,
    string? LogoFileName,
    string? FooterLeftText,
    bool ShowFooterCredit,
    string? FooterCreditName,
    string? FooterCreditUrl);

public interface ISiteSettingsService
{
    Task<SiteSettings> GetAsync(CancellationToken cancellationToken = default);
    Task<bool> IsGalleryEnabledAsync(CancellationToken cancellationToken = default);
    Task UpdateAsync(SiteSettingsUpdateModel model, CancellationToken cancellationToken = default);
}
