namespace UrlShortener.Core;

public class Link
{
    public long Id { get; set; }
    public string Code { get; set; } = "";
    public string OriginalUrl { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public bool IsActive { get; set; } = true;
    public long ClickCount { get; set; }

    /// <summary>SHA-256 of the manage token. Null for links created before tokens existed.</summary>
    public string? ManageTokenHash { get; set; }
}

/// <summary>Minimal projection used by the hot redirect path.</summary>
public record LinkTarget(long Id, string OriginalUrl, DateTime? ExpiresAt, bool IsActive);
