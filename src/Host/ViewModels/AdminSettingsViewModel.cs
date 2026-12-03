using System.ComponentModel.DataAnnotations;
using Passerelle.Domain.Entities;

namespace Passerelle.Host.ViewModels;

public sealed class AdminSettingsViewModel
{
    public bool IsGalleryEnabled { get; set; } = true;

    [Display(Name = "Admin_Settings_SiteName_Label")]
    [Required(ErrorMessage = "Validation_SiteName_Required")]
    [StringLength(80, ErrorMessage = "Validation_SiteName_Length")]
    public string SiteName { get; set; } = SiteSettings.DefaultSiteName;

    public string? CurrentLogoFileName { get; set; }

    [Display(Name = "Admin_Settings_Logo_Label")]
    public IFormFile? LogoFile { get; set; }

    [Display(Name = "Admin_Settings_Logo_Remove")]
    public bool RemoveLogo { get; set; }

    [Display(Name = "Admin_Settings_FooterLeftText_Label")]
    [StringLength(200, ErrorMessage = "Validation_FooterLeftText_Length")]
    public string? FooterLeftText { get; set; }

    [Display(Name = "Admin_Settings_FooterCredit_Label")]
    public bool ShowFooterCredit { get; set; } = true;

    [Display(Name = "Admin_Settings_FooterCreditName_Label")]
    [StringLength(100, ErrorMessage = "Validation_FooterCreditName_Length")]
    public string? FooterCreditName { get; set; }

    [Display(Name = "Admin_Settings_FooterCreditUrl_Label")]
    [StringLength(250, ErrorMessage = "Validation_FooterCreditUrl_Length")]
    public string? FooterCreditUrl { get; set; }

    public bool Saved { get; set; }
}
