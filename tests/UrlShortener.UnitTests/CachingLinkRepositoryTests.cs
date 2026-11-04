using Microsoft.Extensions.Caching.Memory;
using UrlShortener.Core;
using UrlShortener.Infrastructure;

namespace UrlShortener.UnitTests;

public class CachingLinkRepositoryTests
{
    private readonly FakeLinkRepository _inner = new();
    private readonly CachingLinkRepository _cached;

    public CachingLinkRepositoryTests() =>
        _cached = new CachingLinkRepository(_inner, new MemoryCache(new MemoryCacheOptions()));

    private async Task<Link> AddLinkAsync(string code)
    {
        var link = new Link { Code = code, OriginalUrl = "https://example.com/" + code };
        await _cached.AddAsync(link);
        return link;
    }

    [Fact]
    public async Task Resolve_HitsTheDatabaseOnlyOncePerCode()
    {
        await AddLinkAsync("hot");

        for (var i = 0; i < 5; i++)
            Assert.Equal("https://example.com/hot", (await _cached.ResolveAsync("hot"))!.OriginalUrl);

        Assert.Equal(1, _inner.ResolveCalls);
    }

    [Fact]
    public async Task Resolve_DoesNotCacheMisses()
    {
        Assert.Null(await _cached.ResolveAsync("later"));

        await AddLinkAsync("later"); // created right after a miss

        Assert.NotNull(await _cached.ResolveAsync("later"));
        Assert.Equal(2, _inner.ResolveCalls);
    }

    [Fact]
    public async Task Resolve_CachesCodesIndependently()
    {
        await AddLinkAsync("one");
        await AddLinkAsync("two");

        await _cached.ResolveAsync("one");
        await _cached.ResolveAsync("two");
        await _cached.ResolveAsync("one");
        await _cached.ResolveAsync("two");

        Assert.Equal(2, _inner.ResolveCalls);
    }

    [Fact]
    public async Task Deactivate_EvictsTheCachedTarget()
    {
        var link = await AddLinkAsync("gone");
        Assert.True((await _cached.ResolveAsync("gone"))!.IsActive); // now cached

        await _cached.DeactivateAsync(link.Id);

        Assert.False((await _cached.ResolveAsync("gone"))!.IsActive);
        Assert.Equal(2, _inner.ResolveCalls);
    }

    [Fact]
    public async Task Deactivate_WorksWhenLinkWasNeverCached()
    {
        var link = await AddLinkAsync("cold");

        await _cached.DeactivateAsync(link.Id);

        Assert.False(_inner.Links.Single().IsActive);
    }
}
