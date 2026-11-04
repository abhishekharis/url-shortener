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
    public async Task Resolve_ReturnsUrlAndCountsClick()
    {
        var created = await _service.CreateAsync("https://example.com/x", "go-x", null, "short.test");

        var result = await _service.ResolveAsync("go-x");

        Assert.Equal(ResolveStatus.Found, result.Status);
        Assert.Equal("https://example.com/x", result.Url);
        Assert.Equal(1, _repo.Links.Single(l => l.Id == created.Link!.Id).ClickCount);
    }

    [Fact]
    public async Task Resolve_ReturnsNotFoundForUnknownCode()
    {
        var result = await _service.ResolveAsync("missing");

        Assert.Equal(ResolveStatus.NotFound, result.Status);
        Assert.Null(result.Url);
    }

    [Fact]
    public async Task Resolve_ReturnsNotFoundForInactiveLink()
    {
        await _service.CreateAsync("https://example.com", "inactive", null, "short.test");
        _repo.Links.Single().IsActive = false;

        var result = await _service.ResolveAsync("inactive");

        Assert.Equal(ResolveStatus.NotFound, result.Status);
        Assert.Equal(0, _repo.Links.Single().ClickCount);
    }

    [Fact]
    public async Task Resolve_ReturnsExpiredOnceExpiryPassesAndDoesNotCountClick()
    {
        await _service.CreateAsync("https://example.com", "short-lived", 1, "short.test");

        Assert.Equal(ResolveStatus.Found, (await _service.ResolveAsync("short-lived")).Status);

        _clock.Advance(TimeSpan.FromDays(1)); // exactly at expiry counts as expired
        var result = await _service.ResolveAsync("short-lived");

        Assert.Equal(ResolveStatus.Expired, result.Status);
        Assert.Null(result.Url);
        Assert.Equal(1, _repo.Links.Single().ClickCount);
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

    public Task<LinkTarget?> ResolveAsync(string code, CancellationToken ct = default) =>
        Task.FromResult(Links.SingleOrDefault(l => l.Code == code) is { } l
            ? new LinkTarget(l.Id, l.OriginalUrl, l.ExpiresAt, l.IsActive)
            : null);

    public Task IncrementClicksAsync(long id, CancellationToken ct = default)
    {
        Links.Single(l => l.Id == id).ClickCount++;
        return Task.CompletedTask;
    }
}
