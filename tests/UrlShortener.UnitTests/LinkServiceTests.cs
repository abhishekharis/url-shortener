using UrlShortener.Core;

namespace UrlShortener.UnitTests;

public class LinkServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 3, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeLinkRepository _repo = new();
    private readonly FakeClock _clock = new(Now);
    private readonly LinkService _service;

    public LinkServiceTests() => _service = new LinkService(_repo, _clock);

    [Fact]
    public async Task Create_GeneratesBase62CodeFromId()
    {
        var result = await _service.CreateAsync("https://example.com", null, null, "short.test");

        Assert.True(result.Succeeded);
        // First identity value is 1; codes are offset by 62^5 so they have at least 6 characters.
        Assert.Equal("100001", result.Link!.Code);
        Assert.Equal("100001", _repo.Links[0].Code);
    }

    [Fact]
    public async Task Create_GeneratesDistinctCodesForEachLink()
    {
        var a = await _service.CreateAsync("https://example.com/a", null, null, "short.test");
        var b = await _service.CreateAsync("https://example.com/b", null, null, "short.test");

        Assert.NotEqual(a.Link!.Code, b.Link!.Code);
    }

    [Fact]
    public async Task Create_UsesCustomAliasAsCode()
    {
        var result = await _service.CreateAsync("https://example.com", "  my-link  ", null, "short.test");

        Assert.Equal("my-link", result.Link!.Code);
    }

    [Fact]
    public async Task Create_RejectsTakenAlias()
    {
        await _service.CreateAsync("https://example.com/1", "taken", null, "short.test");
        var result = await _service.CreateAsync("https://example.com/2", "taken", null, "short.test");

        Assert.False(result.Succeeded);
        Assert.Equal("That alias is already taken.", result.Error);
        Assert.Single(_repo.Links);
    }

    [Theory]
    [InlineData("ab")]
    [InlineData("api")]
    public async Task Create_RejectsInvalidOrReservedAlias(string alias)
    {
        var result = await _service.CreateAsync("https://example.com", alias, null, "short.test");

        Assert.False(result.Succeeded);
        Assert.Empty(_repo.Links);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("")]
    [InlineData("https://short.test/abc")]
    public async Task Create_RejectsInvalidUrls(string url)
    {
        var result = await _service.CreateAsync(url, null, null, "short.test");

        Assert.False(result.Succeeded);
        Assert.NotNull(result.Error);
        Assert.Empty(_repo.Links);
    }

    [Fact]
    public async Task Create_TreatsBlankAliasAsNoAlias()
    {
        var result = await _service.CreateAsync("https://example.com", "   ", null, "short.test");

        Assert.Equal("100001", result.Link!.Code);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(30)]
    public async Task Create_SetsExpiryFromDays(int days)
    {
        var result = await _service.CreateAsync("https://example.com", null, days, "short.test");

        Assert.Equal(Now.UtcDateTime, result.Link!.CreatedAt);
        Assert.Equal(Now.UtcDateTime.AddDays(days), result.Link.ExpiresAt);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task Create_NeverExpiresWhenDaysMissingOrNotPositive(int? days)
    {
        var result = await _service.CreateAsync("https://example.com", null, days, "short.test");

        Assert.Null(result.Link!.ExpiresAt);
    }

    [Fact]
    public async Task Create_StoresNormalizedUrl()
    {
        var result = await _service.CreateAsync("  HTTPS://Example.com  ", null, null, "short.test");

        Assert.Equal("https://example.com/", result.Link!.OriginalUrl);
    }

    [Fact]
    public async Task Resolve_ReturnsUrlAndLinkId()
    {
        var created = await _service.CreateAsync("https://example.com/x", "go-x", null, "short.test");

        var result = await _service.ResolveAsync("go-x");

        Assert.Equal(ResolveStatus.Found, result.Status);
        Assert.Equal("https://example.com/x", result.Url);
        Assert.Equal(created.Link!.Id, result.LinkId);
    }

    [Fact]
    public async Task Resolve_ReturnsNotFoundForUnknownCode()
    {
        var result = await _service.ResolveAsync("missing");

        Assert.Equal(ResolveStatus.NotFound, result.Status);
        Assert.Null(result.Url);
    }

    [Fact]
    public async Task Resolve_ReturnsNotFoundForDeactivatedLink()
    {
        var created = await _service.CreateAsync("https://example.com", "inactive", null, "short.test");
        await _service.DeactivateAsync(created.Link!);

        Assert.Equal(ResolveStatus.NotFound, (await _service.ResolveAsync("inactive")).Status);
    }

    [Fact]
    public async Task Resolve_ReturnsExpiredOnceExpiryPasses()
    {
        await _service.CreateAsync("https://example.com", "short-lived", 1, "short.test");

        Assert.Equal(ResolveStatus.Found, (await _service.ResolveAsync("short-lived")).Status);

        _clock.Advance(TimeSpan.FromDays(1)); // exactly at expiry counts as expired
        var result = await _service.ResolveAsync("short-lived");

        Assert.Equal(ResolveStatus.Expired, result.Status);
        Assert.Null(result.Url);
    }

    [Fact]
    public async Task Create_ReturnsManageTokenAndStoresOnlyItsHash()
    {
        var result = await _service.CreateAsync("https://example.com", null, null, "short.test");

        Assert.False(string.IsNullOrEmpty(result.ManageToken));
        Assert.NotEqual(result.ManageToken, result.Link!.ManageTokenHash);
        Assert.Equal(ManageToken.Hash(result.ManageToken!), result.Link.ManageTokenHash);
    }

    [Fact]
    public async Task Create_IssuesDifferentTokensPerLink()
    {
        var a = await _service.CreateAsync("https://example.com/a", null, null, "short.test");
        var b = await _service.CreateAsync("https://example.com/b", null, null, "short.test");

        Assert.NotEqual(a.ManageToken, b.ManageToken);
    }

    [Fact]
    public async Task Authorize_AcceptsOnlyTheCorrectToken()
    {
        var a = await _service.CreateAsync("https://example.com/a", "link-a", null, "short.test");
        var b = await _service.CreateAsync("https://example.com/b", "link-b", null, "short.test");

        Assert.NotNull(await _service.AuthorizeAsync("link-a", a.ManageToken));
        Assert.Null(await _service.AuthorizeAsync("link-a", b.ManageToken)); // another link's token
        Assert.Null(await _service.AuthorizeAsync("link-a", "wrong"));
        Assert.Null(await _service.AuthorizeAsync("link-a", null));
        Assert.Null(await _service.AuthorizeAsync("link-a", ""));
        Assert.Null(await _service.AuthorizeAsync("missing", a.ManageToken));
    }

    [Fact]
    public async Task Authorize_RejectsLinksCreatedWithoutAToken()
    {
        await _service.CreateAsync("https://example.com", "legacy", null, "short.test");
        _repo.Links.Single().ManageTokenHash = null;

        Assert.Null(await _service.AuthorizeAsync("legacy", ""));
        Assert.Null(await _service.AuthorizeAsync("legacy", "anything"));
    }

    [Fact]
    public async Task Stats_ReturnsThirtyContiguousDaysWithZeroFill()
    {
        var created = await _service.CreateAsync("https://example.com", "stat-link", null, "short.test");
        var today = DateOnly.FromDateTime(Now.UtcDateTime);
        _repo.Clicks.Add(new ClickEvent(created.Link!.Id, Now.UtcDateTime, "news.example", null, null));
        _repo.Clicks.Add(new ClickEvent(created.Link.Id, Now.UtcDateTime, "news.example", null, null));
        _repo.Clicks.Add(new ClickEvent(created.Link.Id, Now.UtcDateTime.AddDays(-3), null, null, null));
        _repo.Clicks.Add(new ClickEvent(created.Link.Id, Now.UtcDateTime.AddDays(-45), null, null, null)); // outside window

        var stats = await _service.GetStatsAsync(created.Link);

        Assert.Equal(LinkService.StatsDays, stats.Daily.Count);
        Assert.Equal(today, stats.Daily[^1].Day);
        Assert.Equal(today.AddDays(-29), stats.Daily[0].Day);
        Assert.Equal(2, stats.Daily[^1].Clicks);
        Assert.Equal(1, stats.Daily.Single(d => d.Day == today.AddDays(-3)).Clicks);
        Assert.Equal(3, stats.Daily.Sum(d => d.Clicks));
        Assert.Equal("news.example", stats.TopReferrers[0].Referrer);
    }

    [Fact]
    public async Task Stats_TotalComesFromLinkClickCount()
    {
        var created = await _service.CreateAsync("https://example.com", "total", null, "short.test");
        await _repo.AddClicksAsync([new ClickEvent(created.Link!.Id, Now.UtcDateTime, null, null, null)]);

        var stats = await _service.GetStatsAsync(_repo.Links.Single());

        Assert.Equal(1, stats.TotalClicks);
    }

    [Fact]
    public async Task PurgeExpired_RemovesOnlyLinksExpiredLongerThanGrace()
    {
        await _service.CreateAsync("https://example.com/1", "stale", 1, "short.test");   // expires day 1
        await _service.CreateAsync("https://example.com/2", "recent", 10, "short.test"); // expires day 10
        await _service.CreateAsync("https://example.com/3", "forever", null, "short.test");

        _clock.Advance(TimeSpan.FromDays(9)); // "stale" expired 8 days ago, "recent" not yet expired

        var removed = await _service.PurgeExpiredAsync(TimeSpan.FromDays(7));

        Assert.Equal(1, removed);
        Assert.Equal(["recent", "forever"], _repo.Links.Select(l => l.Code));
    }

    [Fact]
    public async Task PurgeExpired_KeepsRecentlyExpiredLinksWithinGrace()
    {
        await _service.CreateAsync("https://example.com", "just-expired", 1, "short.test");
        _clock.Advance(TimeSpan.FromDays(3));

        Assert.Equal(0, await _service.PurgeExpiredAsync(TimeSpan.FromDays(7)));
        Assert.Single(_repo.Links);
    }

    [Fact]
    public async Task Get_ReturnsLinkByCode()
    {
        await _service.CreateAsync("https://example.com", "lookup", null, "short.test");

        Assert.NotNull(await _service.GetAsync("lookup"));
        Assert.Null(await _service.GetAsync("nope"));
    }
}

internal sealed class FakeClock(DateTimeOffset now) : TimeProvider
{
    private DateTimeOffset _now = now;
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan by) => _now += by;
}

internal sealed class FakeLinkRepository : ILinkRepository
{
    private long _nextId = 1;
    public List<Link> Links { get; } = [];

    public Task AddAsync(Link link, CancellationToken ct = default)
    {
        if (Links.Any(l => l.Code == link.Code)) throw new CodeTakenException();
        link.Id = _nextId++;
        Links.Add(link);
        return Task.CompletedTask;
    }

    public Task UpdateCodeAsync(long id, string code, CancellationToken ct = default)
    {
        Links.Single(l => l.Id == id).Code = code;
        return Task.CompletedTask;
    }

    public Task<Link?> GetByCodeAsync(string code, CancellationToken ct = default) =>
        Task.FromResult(Links.SingleOrDefault(l => l.Code == code));

    public int ResolveCalls { get; private set; }

    public Task<int> DeleteExpiredAsync(DateTime cutoffUtc, CancellationToken ct = default) =>
        Task.FromResult(Links.RemoveAll(l => l.ExpiresAt < cutoffUtc));

    public Task<LinkTarget?> ResolveAsync(string code, CancellationToken ct = default)
    {
        ResolveCalls++;
        return Task.FromResult(Links.SingleOrDefault(l => l.Code == code) is { } l
            ? new LinkTarget(l.Id, l.OriginalUrl, l.ExpiresAt, l.IsActive)
            : null);
    }

    public Task DeactivateAsync(long id, CancellationToken ct = default)
    {
        Links.Single(l => l.Id == id).IsActive = false;
        return Task.CompletedTask;
    }

    public List<ClickEvent> Clicks { get; } = [];

    public Task AddClicksAsync(IReadOnlyList<ClickEvent> clicks, CancellationToken ct = default)
    {
        Clicks.AddRange(clicks);
        foreach (var c in clicks) Links.Single(l => l.Id == c.LinkId).ClickCount++;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<DayCount>> GetDailyClicksAsync(long linkId, DateTime sinceUtc, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<DayCount>>(Clicks
            .Where(c => c.LinkId == linkId && c.ClickedAt >= sinceUtc)
            .GroupBy(c => DateOnly.FromDateTime(c.ClickedAt))
            .Select(g => new DayCount(g.Key, g.Count()))
            .ToList());

    public Task<IReadOnlyList<ReferrerCount>> GetTopReferrersAsync(long linkId, int take, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ReferrerCount>>(Clicks
            .Where(c => c.LinkId == linkId)
            .GroupBy(c => c.Referrer ?? "Direct / unknown")
            .Select(g => new ReferrerCount(g.Key, g.Count()))
            .OrderByDescending(r => r.Clicks)
            .Take(take)
            .ToList());
}
