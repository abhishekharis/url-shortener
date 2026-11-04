using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;

namespace UrlShortener.IntegrationTests;

[Collection("db")]
public class LinkApiTests(SqlServerFixture sql) : ApiTestBase(sql)
{
    [Fact]
    public async Task Create_ReturnsShortUrlManageTokenAndDefaultThirtyDayExpiry()
    {
        var link = await CreateAsync("https://example.com/long/path?x=1");

        Assert.EndsWith("/" + link.Code, link.ShortUrl);
        Assert.False(string.IsNullOrEmpty(link.ManageToken));
        Assert.Contains($"/stats/{link.Code}?token={link.ManageToken}", link.ManageUrl);
        Assert.Equal(0, link.ClickCount);
        Assert.NotNull(link.ExpiresAt);
        Assert.InRange((link.ExpiresAt!.Value - link.CreatedAt).TotalDays, 29.99, 30.01);
    }

    [Fact]
    public async Task Create_WithZeroExpiryDays_NeverExpires()
    {
        var link = await CreateAsync(expiryDays: 0);

        Assert.Null(link.ExpiresAt);
    }

    [Fact]
    public async Task Create_WithoutAlias_GeneratesBase62Code()
    {
        var response = await PostLinkAsync(new { url = "https://example.com/generated" });
        var link = (await response.Content.ReadFromJsonAsync<Created>(Json))!;

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Matches("^[0-9A-Za-z]{6,}$", link.Code);
        Assert.Equal(HttpStatusCode.Found, (await VisitAsync(link.Code)).StatusCode);
    }

    [Fact]
    public async Task Create_ManyGeneratedLinks_AllGetDistinctWorkingCodes()
    {
        // Past the 62nd link the last character wraps, so codes start differing only by case.
        // This used to violate the unique index under SQL Server's case-insensitive default collation.
        var codes = new List<string>();
        for (var i = 0; i < 75; i++)
        {
            var response = await PostLinkAsync(new { url = $"https://example.com/bulk/{i}" });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            codes.Add((await response.Content.ReadFromJsonAsync<Created>(Json))!.Code);
        }

        Assert.Equal(75, codes.Distinct(StringComparer.Ordinal).Count());
        var sample = codes[^1];
        var redirect = await VisitAsync(sample);
        Assert.Equal("https://example.com/bulk/74", redirect.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Aliases_AreCaseSensitive()
    {
        var upper = UniqueAlias("Case").ToUpperInvariant();
        var lower = upper.ToLowerInvariant();

        await CreateAsync("https://example.com/upper", upper);
        await CreateAsync("https://example.com/lower", lower);

        Assert.Equal("https://example.com/upper", (await VisitAsync(upper)).Headers.Location!.ToString());
        Assert.Equal("https://example.com/lower", (await VisitAsync(lower)).Headers.Location!.ToString());
    }

    [Fact]
    public async Task Create_DuplicateAlias_ReturnsBadRequest()
    {
        var alias = UniqueAlias("dup");
        await CreateAsync(alias: alias);

        var response = await PostLinkAsync(new { url = "https://example.com/other", alias });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("already taken", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("ftp://example.com/file", null)]
    [InlineData("not a url", null)]
    [InlineData("", null)]
    [InlineData("https://example.com", "ab")]       // alias too short
    [InlineData("https://example.com", "swagger")]  // reserved
    [InlineData("https://example.com", "has space")]
    public async Task Create_InvalidInput_ReturnsBadRequestWithError(string url, string? alias)
    {
        var response = await PostLinkAsync(new { url, alias });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("error", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Create_LinkToTheServiceItself_IsRejected()
    {
        var response = await PostLinkAsync(new { url = "http://localhost/anything" }); // test server host is "localhost"

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Redirect_Returns302WithoutCachingToOriginalUrl()
    {
        var link = await CreateAsync("https://example.com/target?a=b&c=d");

        var response = await VisitAsync(link.Code);

        Assert.Equal(HttpStatusCode.Found, response.StatusCode); // 302, not 301, so every click is counted
        Assert.Equal("https://example.com/target?a=b&c=d", response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Redirect_UnknownCode_Returns404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await VisitAsync("does-not-exist")).StatusCode);
    }

    [Fact]
    public async Task Redirect_ExpiredLink_Returns410()
    {
        var link = await CreateAsync(expiryDays: 1);
        await Factory.WithDbAsync(db => db.Database.ExecuteSqlRawAsync(
            "UPDATE Links SET ExpiresAt = DATEADD(day, -2, SYSUTCDATETIME()) WHERE Code = {0}", link.Code));
        // The first visit may be served from the 60s cache (stored as not-yet-expired), but expiry is re-checked on every request.
        Assert.Equal(HttpStatusCode.Gone, (await VisitAsync(link.Code)).StatusCode);
    }

    [Fact]
    public async Task GetLink_IsPublicButNeverExposesTheManageToken()
    {
        var link = await CreateAsync();

        var body = await (await Client.GetAsync($"/api/links/{link.Code}")).Content.ReadAsStringAsync();

        Assert.Contains(link.Code, body);
        Assert.DoesNotContain(link.ManageToken, body);
        Assert.DoesNotContain("manageToken", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("hash", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetLink_Unknown_Returns404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await Client.GetAsync("/api/links/nope-nope")).StatusCode);
    }
}
