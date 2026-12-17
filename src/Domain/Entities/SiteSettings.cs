using Passerelle.Domain.Common;

namespace Passerelle.Domain.Entities;

public class SiteSettings : AuditableEntity
{
    public const string DefaultSiteName = "Passerelle";
    public const string DefaultFooterCreditName = "debugmoi";
    public const string DefaultFooterCreditUrl = "https://debugmoi.fr";

    public bool IsGalleryEnabled { get; set; } = true;
    public string SiteName { get; set; } = DefaultSiteName;
    public string? LogoFileName { get; set; }
    public string? FooterLeftText { get; set; }
    public bool ShowFooterCredit { get; set; } = true;
    public string? FooterCreditName { get; set; } = DefaultFooterCreditName;
    public string? FooterCreditUrl { get; set; } = DefaultFooterCreditUrl;
}
