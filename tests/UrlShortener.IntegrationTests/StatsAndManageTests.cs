using System.Net;
using System.Net.Http.Json;

namespace UrlShortener.IntegrationTests;

[Collection("db")]
public class StatsAndManageTests(SqlServerFixture sql) : ApiTestBase(sql)
{
    [Fact]
    public async Task Clicks_AreRecordedAsynchronouslyAndAppearInStats()
    {
        var link = await CreateAsync("https://example.com/counted");

        await VisitAsync(link.Code, referer: "https://news.example/story");
        await VisitAsync(link.Code, referer: "https://news.example/other");
        await VisitAsync(link.Code);

        var stats = await Eventually.WaitForAsync(() => GetStatsAsync(link.Code, link.ManageToken), s => s?.TotalClicks >= 3);

        Assert.NotNull(stats);
        Assert.Equal(3, stats.TotalClicks);
        Assert.Equal(30, stats.Daily.Count);
        Assert.Equal(3, stats.Daily.Sum(d => d.Clicks));
        Assert.Equal(3, stats.Daily[^1].Clicks); // all three happened today
        Assert.Equal(2, stats.TopReferrers.Single(r => r.Referrer == "news.example").Clicks);
        Assert.Equal(1, stats.TopReferrers.Single(r => r.Referrer.StartsWith("Direct")).Clicks);
    }

    [Fact]
    public async Task Clicks_AreCountedPerLink()
    {
        var a = await CreateAsync();
        var b = await CreateAsync();

        await VisitAsync(a.Code);
        await VisitAsync(a.Code);
        await VisitAsync(b.Code);

        var statsA = await Eventually.WaitForAsync(() => GetStatsAsync(a.Code, a.ManageToken), s => s?.TotalClicks >= 2);
        var statsB = await Eventually.WaitForAsync(() => GetStatsAsync(b.Code, b.ManageToken), s => s?.TotalClicks >= 1);

        Assert.Equal(2, statsA!.TotalClicks);
        Assert.Equal(1, statsB!.TotalClicks);
    }

    [Fact]
    public async Task PublicLinkInfo_ShowsTheClickCount()
    {
        var link = await CreateAsync();
        await VisitAsync(link.Code);

        var count = await Eventually.WaitForAsync(
            async () => (await Client.GetFromJsonAsync<Created>($"/api/links/{link.Code}", Json))!.ClickCount, c => c >= 1);

        Assert.Equal(1, count);
    }

    [Fact]
    public async Task Stats_RequireTheCorrectToken()
    {
        var mine = await CreateAsync();
        var other = await CreateAsync();

        Assert.NotNull(await GetStatsAsync(mine.Code, mine.ManageToken));
        Assert.Null(await GetStatsAsync(mine.Code, null));
        Assert.Null(await GetStatsAsync(mine.Code, "wrong-token"));
        Assert.Null(await GetStatsAsync(mine.Code, other.ManageToken)); // another link's token doesn't work
        Assert.Null(await GetStatsAsync("no-such-link", mine.ManageToken));
    }

    [Fact]
    public async Task Delete_RequiresTheCorrectToken()
    {
        var link = await CreateAsync("https://example.com/keep");

        Assert.Equal(HttpStatusCode.NotFound, await DeleteAsync(link.Code, null));
        Assert.Equal(HttpStatusCode.NotFound, await DeleteAsync(link.Code, "wrong"));

        Assert.Equal(HttpStatusCode.Found, (await VisitAsync(link.Code)).StatusCode); // still alive
    }

    [Fact]
    public async Task Delete_DeactivatesTheLinkImmediatelyEvenAfterItWasCached()
    {
        var link = await CreateAsync("https://example.com/bye");
        Assert.Equal(HttpStatusCode.Found, (await VisitAsync(link.Code)).StatusCode); // warms the redirect cache

        Assert.Equal(HttpStatusCode.NoContent, await DeleteAsync(link.Code, link.ManageToken));

        Assert.Equal(HttpStatusCode.NotFound, (await VisitAsync(link.Code)).StatusCode);
        var stats = await GetStatsAsync(link.Code, link.ManageToken);
        Assert.False(stats!.IsActive); // the owner can still see stats for a deactivated link
    }

    [Fact]
    public async Task Alias_StaysReservedAfterDeactivation()
    {
        var alias = UniqueAlias("kept");
        var link = await CreateAsync(alias: alias);
        await DeleteAsync(link.Code, link.ManageToken);

        var response = await PostLinkAsync(new { url = "https://example.com/new", alias });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
