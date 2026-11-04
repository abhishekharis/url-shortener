namespace UrlShortener.Core;

public class CodeTakenException : Exception;

public interface ILinkRepository
{
    /// <summary>Inserts the link and populates <see cref="Link.Id"/>. Throws <see cref="CodeTakenException"/> on a duplicate code.</summary>
    Task AddAsync(Link link, CancellationToken ct = default);
    Task UpdateCodeAsync(long id, string code, CancellationToken ct = default);
    Task<Link?> GetByCodeAsync(string code, CancellationToken ct = default);
    Task<LinkTarget?> ResolveAsync(string code, CancellationToken ct = default);
    Task IncrementClicksAsync(long id, CancellationToken ct = default);
}

public record CreateLinkResult(Link? Link, string? Error)
{
    public bool Succeeded => Link is not null;
}

public enum ResolveStatus { Found, NotFound, Expired }

public record ResolveResult(ResolveStatus Status, string? Url = null);

public class LinkService(ILinkRepository repository, TimeProvider clock)
{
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

        var now = clock.GetUtcNow().UtcDateTime;
        var link = new Link
        {
            // Generated codes need the DB identity first, so use a unique placeholder until then.
            Code = alias ?? Guid.NewGuid().ToString("N"),
            OriginalUrl = uri!.AbsoluteUri,
            CreatedAt = now,
            ExpiresAt = expiryDays is > 0 ? now.AddDays(expiryDays.Value) : null,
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

        return new(link, null);
    }

    public Task<Link?> GetAsync(string code, CancellationToken ct = default) =>
        repository.GetByCodeAsync(code, ct);

    public async Task<ResolveResult> ResolveAsync(string code, CancellationToken ct = default)
    {
        var target = await repository.ResolveAsync(code, ct);
        if (target is null || !target.IsActive) return new(ResolveStatus.NotFound);
        if (target.ExpiresAt is { } exp && exp <= clock.GetUtcNow().UtcDateTime) return new(ResolveStatus.Expired);

        await repository.IncrementClicksAsync(target.Id, ct);
        return new(ResolveStatus.Found, target.OriginalUrl);
    }
}
