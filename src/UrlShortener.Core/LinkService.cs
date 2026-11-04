namespace UrlShortener.Core;

public class CodeTakenException : Exception;

public interface ILinkRepository
{
    /// <summary>Inserts the link and populates <see cref="Link.Id"/>. Throws <see cref="CodeTakenException"/> on a duplicate code.</summary>
    Task AddAsync(Link link, CancellationToken ct = default);
    Task UpdateCodeAsync(long id, string code, CancellationToken ct = default);
    Task<Link?> GetByCodeAsync(string code, CancellationToken ct = default);
    Task<LinkTarget?> ResolveAsync(string code, CancellationToken ct = default);
    Task DeactivateAsync(long id, CancellationToken ct = default);

    /// <summary>Deletes links that expired before <paramref name="cutoffUtc"/> (their clicks go with them). Returns how many.</summary>
    Task<int> DeleteExpiredAsync(DateTime cutoffUtc, CancellationToken ct = default);

    /// <summary>Stores click rows and bumps each link's <see cref="Link.ClickCount"/>.</summary>
    Task AddClicksAsync(IReadOnlyList<ClickEvent> clicks, CancellationToken ct = default);
    Task<IReadOnlyList<DayCount>> GetDailyClicksAsync(long linkId, DateTime sinceUtc, CancellationToken ct = default);
    Task<IReadOnlyList<ReferrerCount>> GetTopReferrersAsync(long linkId, int take, CancellationToken ct = default);
}

public record CreateLinkResult(Link? Link, string? Error, string? ManageToken = null)
{
    public bool Succeeded => Link is not null;
}

public enum ResolveStatus { Found, NotFound, Expired }

public record ResolveResult(ResolveStatus Status, string? Url = null, long LinkId = 0);

public class LinkService(ILinkRepository repository, TimeProvider clock)
{
    public const int StatsDays = 30;
    public const int TopReferrerCount = 5;

    // 62^5 keeps generated codes at 6+ characters.
    private const long CodeOffset = 916_132_832;

    public async Task<CreateLinkResult> CreateAsync(
        string? url, string? alias, int? expiryDays, string? ownHost, CancellationToken ct = default)
    {
        if (!UrlValidator.TryNormalizeUrl(url, ownHost, out var uri, out var error))
            return new(null, error);

        alias = string.IsNullOrWhiteSpace(alias) ? null : alias.Trim();
        if (alias is not null && !UrlValidator.TryValidateAlias(alias, out error))
            return new(null, error);

        var token = ManageToken.Generate();
        var now = clock.GetUtcNow().UtcDateTime;
        var link = new Link
        {
            // Generated codes need the DB identity first, so use a unique placeholder until then.
            Code = alias ?? Guid.NewGuid().ToString("N"),
            OriginalUrl = uri!.AbsoluteUri,
            CreatedAt = now,
            ExpiresAt = expiryDays is > 0 ? now.AddDays(expiryDays.Value) : null,
            ManageTokenHash = ManageToken.Hash(token),
        };

        try
        {
            await repository.AddAsync(link, ct);
        }
        catch (CodeTakenException)
        {
            return new(null, "That alias is already taken.");
        }

        if (alias is null)
        {
            link.Code = Base62.Encode(link.Id + CodeOffset);
            await repository.UpdateCodeAsync(link.Id, link.Code, ct);
        }

        return new(link, null, token);
    }

    public Task<Link?> GetAsync(string code, CancellationToken ct = default) =>
        repository.GetByCodeAsync(code, ct);

    /// <summary>Returns the link only if <paramref name="token"/> is its manage token; callers should treat null as "not found".</summary>
    public async Task<Link?> AuthorizeAsync(string code, string? token, CancellationToken ct = default)
    {
        var link = await repository.GetByCodeAsync(code, ct);
        return link is not null && ManageToken.Verify(token, link.ManageTokenHash) ? link : null;
    }

    public Task DeactivateAsync(Link link, CancellationToken ct = default) =>
        repository.DeactivateAsync(link.Id, ct);

    /// <summary>Removes links that have been expired for longer than <paramref name="grace"/>.</summary>
    public Task<int> PurgeExpiredAsync(TimeSpan grace, CancellationToken ct = default) =>
        repository.DeleteExpiredAsync(clock.GetUtcNow().UtcDateTime - grace, ct);

    public async Task<LinkStats> GetStatsAsync(Link link, CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var first = today.AddDays(-(StatsDays - 1));

        var counts = (await repository.GetDailyClicksAsync(link.Id, first.ToDateTime(TimeOnly.MinValue), ct))
            .ToDictionary(d => d.Day, d => d.Clicks);

        // Fill days without clicks so the chart has a continuous axis.
        var daily = Enumerable.Range(0, StatsDays)
            .Select(i => first.AddDays(i))
            .Select(day => new DayCount(day, counts.GetValueOrDefault(day)))
            .ToList();

        var referrers = await repository.GetTopReferrersAsync(link.Id, TopReferrerCount, ct);
        return new LinkStats(link.ClickCount, daily, referrers);
    }

    /// <summary>Looks up the redirect target. Recording the click is the caller's job so it can happen off the request path.</summary>
    public async Task<ResolveResult> ResolveAsync(string code, CancellationToken ct = default)
    {
        var target = await repository.ResolveAsync(code, ct);
        if (target is null || !target.IsActive) return new(ResolveStatus.NotFound);
        if (target.ExpiresAt is { } exp && exp <= clock.GetUtcNow().UtcDateTime) return new(ResolveStatus.Expired);

        return new(ResolveStatus.Found, target.OriginalUrl, target.Id);
    }
}
