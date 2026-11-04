using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace UrlShortener.IntegrationTests;

[Collection("db")]
public partial class PageTests(SqlServerFixture sql) : ApiTestBase(sql)
{
    [GeneratedRegex(@"name=""__RequestVerificationToken""[^>]*value=""([^""]+)""")]
    private static partial Regex AntiforgeryPattern();

    [GeneratedRegex(@"id=""short-url"" href=""([^""]+)""")]
    private static partial Regex ShortUrlPattern();

    [GeneratedRegex(@"href=""(http://localhost/stats/[^""]+)""")]
    private static partial Regex ManageUrlPattern();

    /// <summary>Posts the home-page form like a browser: fetch the page (cookie + token), then submit.</summary>
    private async Task<HttpResponseMessage> SubmitFormAsync(string url, string alias = "", int expiryDays = 7)
    {
        var home = await Client.GetStringAsync("/");
        var token = AntiforgeryPattern().Match(home).Groups[1].Value;
        return await Client.PostAsync("/", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Url"] = url, ["Alias"] = alias, ["ExpiryDays"] = expiryDays.ToString(), ["__RequestVerificationToken"] = token,
        }));
    }

    [Fact]
    public async Task Home_RendersTheCreateForm()
    {
        var response = await Client.GetAsync("/");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("name=\"Url\"", html);
        Assert.Contains("name=\"Alias\"", html);
        Assert.Contains("name=\"ExpiryDays\"", html);
        Assert.DoesNotContain("id=\"short-url\"", html);
    }

    [Fact]
    public async Task Form_CreatesLink_RedirectsToResult_AndShowsManageLinkOnlyOnce()
    {
        var alias = UniqueAlias("form");

        var post = await SubmitFormAsync("https://example.com/from-form", alias);
        Assert.Equal(HttpStatusCode.Redirect, post.StatusCode); // post/redirect/get, so a refresh can't create a duplicate
        var resultUrl = post.Headers.Location!.ToString();
        Assert.Contains("created=" + alias, resultUrl);

        var first = await Client.GetStringAsync(resultUrl);
        Assert.Equal("http://localhost/" + alias, ShortUrlPattern().Match(first).Groups[1].Value);
        Assert.Contains("Private stats", first);
        Assert.Matches(ManageUrlPattern(), first);

        var refresh = await Client.GetStringAsync(resultUrl);
        Assert.Contains("id=\"short-url\"", refresh);          // the short link is still shown
        Assert.DoesNotContain("Private stats", refresh);       // but the one-time secret is gone

        Assert.Equal(HttpStatusCode.Found, (await VisitAsync(alias)).StatusCode);
    }

    [Fact]
    public async Task Form_InvalidInput_ReRendersFormWithErrorAndCreatesNothing()
    {
        var response = await SubmitFormAsync("ftp://nope.example");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Only absolute http:// or https:// URLs are allowed.", html);
        Assert.DoesNotContain("id=\"short-url\"", html);
    }

    [Fact]
    public async Task Form_WithoutAntiforgeryToken_IsRejected()
    {
        var response = await Client.PostAsync("/", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Url"] = "https://example.com", ["ExpiryDays"] = "7",
        }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Home_WithUnknownCreatedParameter_ShowsNoResult()
    {
        var html = await Client.GetStringAsync("/?created=does-not-exist");

        Assert.DoesNotContain("id=\"short-url\"", html);
    }

    [Fact]
    public async Task UnknownShortLink_ShowsFriendly404Page()
    {
        var response = await VisitAsync("no-such-link");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("Link not found", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ExpiredShortLink_ShowsFriendly410Page()
    {
        var link = await CreateAsync(expiryDays: 1);
        await Factory.WithDbAsync(db => db.Database.ExecuteSqlRawAsync(
            "UPDATE Links SET ExpiresAt = DATEADD(day, -1, SYSUTCDATETIME()) WHERE Code = {0}", link.Code));

        var response = await VisitAsync(link.Code);

        Assert.Equal(HttpStatusCode.Gone, response.StatusCode);
        Assert.Contains("Link expired", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task StatsPage_RendersForOwner_And404sForWrongToken()
    {
        var link = await CreateAsync("https://example.com/stats-page");

        var ok = await Client.GetAsync($"/stats/{link.Code}?token={link.ManageToken}");
        var html = await ok.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Contains("total clicks", html);
        Assert.Contains("Deactivate link", html);

        Assert.Equal(HttpStatusCode.NotFound, (await Client.GetAsync($"/stats/{link.Code}?token=wrong")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Client.GetAsync($"/stats/{link.Code}")).StatusCode);
    }

    [Fact]
    public async Task StatsPage_DeactivateButton_StopsTheRedirect()
    {
        var link = await CreateAsync("https://example.com/to-deactivate");
        var statsUrl = $"/stats/{link.Code}?token={link.ManageToken}";
        var html = await Client.GetStringAsync(statsUrl);
        var token = AntiforgeryPattern().Match(html).Groups[1].Value;

        var post = await Client.PostAsync($"/stats/{link.Code}?handler=Deactivate&token={link.ManageToken}",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token }));

        Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await VisitAsync(link.Code)).StatusCode);
        Assert.Contains("deactivated", await Client.GetStringAsync(statsUrl));
    }

    [Fact]
    public async Task StatsPage_DeactivateWithWrongToken_DoesNothing()
    {
        var link = await CreateAsync();
        var html = await Client.GetStringAsync($"/stats/{link.Code}?token={link.ManageToken}");
        var token = AntiforgeryPattern().Match(html).Groups[1].Value;

        var post = await Client.PostAsync($"/stats/{link.Code}?handler=Deactivate&token=wrong",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token }));

        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
        Assert.Equal(HttpStatusCode.Found, (await VisitAsync(link.Code)).StatusCode);
    }
}
