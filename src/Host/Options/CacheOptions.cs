namespace Passerelle.Host.Options;

public sealed class CacheOptions
{
    public const string SectionName = "Cache";

    public int SiteSettingsMinutes { get; set; } = 10;

    public int MediaMinutes { get; set; } = 1440;

    public string GetMediaCacheControlHeader() =>
        MediaMinutes > 0
            ? $"public, max-age={(long)MediaMinutes * 60}"
            : "no-store, no-cache";
}
