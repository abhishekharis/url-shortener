namespace UrlShortener.Core;

public class Click
{
    public long Id { get; set; }
    public long LinkId { get; set; }
    public DateTime ClickedAt { get; set; }

    /// <summary>Host of the Referer header only; null when the visit had no referrer.</summary>
    public string? Referrer { get; set; }
    public string? UserAgent { get; set; }

    /// <summary>Salted SHA-256 of the client IP. The raw address is never stored.</summary>
    public string? IpHash { get; set; }
}

/// <summary>A redirect that happened, queued for asynchronous persistence.</summary>
public record ClickEvent(long LinkId, DateTime ClickedAt, string? Referrer, string? UserAgent, string? IpHash);

public record DayCount(DateOnly Day, int Clicks);

public record ReferrerCount(string Referrer, int Clicks);

public record LinkStats(long TotalClicks, IReadOnlyList<DayCount> Daily, IReadOnlyList<ReferrerCount> TopReferrers);
