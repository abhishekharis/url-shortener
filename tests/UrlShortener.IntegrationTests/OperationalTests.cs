using System.Net;

namespace UrlShortener.IntegrationTests;

[Collection("db")]
public class OperationalTests(SqlServerFixture sql) : ApiTestBase(sql)
{
    [Fact]
    public async Task Health_ReportsHealthyWhenTheDatabaseIsReachable()
    {
        var response = await Client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Swagger_DocumentListsTheLinkEndpoints()
    {
        var json = await Client.GetStringAsync("/swagger/v1/swagger.json");

        Assert.Contains("/api/links", json);
        Assert.Contains("/api/links/{code}/stats", json);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/no-such-link")]
    [InlineData("/api/links/no-such-link")]
    public async Task SecurityHeaders_AreSetOnEveryResponse(string path)
    {
        var response = await Client.GetAsync(path);

        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.Contains("default-src 'self'", response.Headers.GetValues("Content-Security-Policy").Single());
    }

    [Fact]
    public async Task SwaggerUi_IsExemptFromTheStrictContentSecurityPolicy()
    {
        var response = await Client.GetAsync("/swagger/index.html");

        Assert.False(response.Headers.Contains("Content-Security-Policy"));
    }

    [Fact]
    public async Task Home_PageDoesNotUseInlineScriptsThatTheCspWouldBlock()
    {
        foreach (var path in new[] { "/", "/status/404" })
        {
            var html = await Client.GetStringAsync(path);
            Assert.DoesNotContain("onsubmit=", html);
            Assert.DoesNotContain("onclick=", html);
        }
    }
}

[Collection("db")]
public class RateLimitTests(SqlServerFixture sql) : ApiTestBase(sql, createPerMinute: 3)
{
    [Fact]
    public async Task CreatingLinks_IsLimitedPerClient_AndReadsAreNot()
    {
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 5; i++)
            statuses.Add((await PostLinkAsync(new { url = $"https://example.com/{i}" })).StatusCode);

        Assert.Equal(3, statuses.Count(s => s == HttpStatusCode.Created));
        Assert.Equal(2, statuses.Count(s => s == HttpStatusCode.TooManyRequests));

        for (var i = 0; i < 10; i++) // GETs aren't affected by the create limit
            Assert.Equal(HttpStatusCode.OK, (await Client.GetAsync("/")).StatusCode);
    }
}
