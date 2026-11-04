using Microsoft.Extensions.Caching.Memory;
using UrlShortener.Core;

namespace UrlShortener.Infrastructure;

/// <summary>
/// Caches the redirect lookup, the only read that happens on every click. Everything else passes straight through.
/// The cache is per instance, so with several instances a deactivated link can keep redirecting for up to <see cref="Ttl"/>.
/// </summary>
public class CachingLinkRepository(ILinkRepository inner, IMemoryCache cache) : ILinkRepository
{
    public static readonly TimeSpan Ttl = TimeSpan.FromSeconds(60);

    private static string TargetKey(string code) => $"target:{code}";
    private static string CodeKey(long id) => $"code:{id}";

    public async Task<LinkTarget?> ResolveAsync(string code, CancellationToken ct = default)
    {
        if (cache.TryGetValue(TargetKey(code), out LinkTarget? cached)) return cached;

        var target = await inner.ResolveAsync(code, ct);
        if (target is not null)
        {
            // Misses aren't cached: a link created a moment later must be reachable immediately.
            cache.Set(TargetKey(code), target, Ttl);
            cache.Set(CodeKey(target.Id), code, Ttl); // lets Deactivate find the entry from just an id
        }
        return target;
    }

    public async Task DeactivateAsync(long id, CancellationToken ct = default)
    {
        await inner.DeactivateAsync(id, ct);
        if (cache.TryGetValue(CodeKey(id), out string? code) && code is not null)
            cache.Remove(TargetKey(code));
    }

    public Task AddAsync(Link link, CancellationToken ct = default) => inner.AddAsync(link, ct);
    public Task UpdateCodeAsync(long id, string code, CancellationToken ct = default) => inner.UpdateCodeAsync(id, code, ct);
    public Task<Link?> GetByCodeAsync(string code, CancellationToken ct = default) => inner.GetByCodeAsync(code, ct);
    public Task<int> DeleteExpiredAsync(DateTime cutoffUtc, CancellationToken ct = default) => inner.DeleteExpiredAsync(cutoffUtc, ct);
    public Task AddClicksAsync(IReadOnlyList<ClickEvent> clicks, CancellationToken ct = default) => inner.AddClicksAsync(clicks, ct);
    public Task<IReadOnlyList<DayCount>> GetDailyClicksAsync(long linkId, DateTime sinceUtc, CancellationToken ct = default) => inner.GetDailyClicksAsync(linkId, sinceUtc, ct);
    public Task<IReadOnlyList<ReferrerCount>> GetTopReferrersAsync(long linkId, int take, CancellationToken ct = default) => inner.GetTopReferrersAsync(linkId, take, ct);
}
