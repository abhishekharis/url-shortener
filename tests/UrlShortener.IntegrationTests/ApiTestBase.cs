using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace UrlShortener.IntegrationTests;

public record Created(string Code, string ShortUrl, string OriginalUrl, DateTime CreatedAt, DateTime? ExpiresAt,
    long ClickCount, string ManageToken, string ManageUrl);

public record DayCountDto(string Day, int Clicks);
public record ReferrerDto(string Referrer, int Clicks);
public record StatsDto(string Code, string OriginalUrl, bool IsActive, long TotalClicks,
    List<DayCountDto> Daily, List<ReferrerDto> TopReferrers);

/// <summary>Each test class gets its own app instance on the shared database; codes are unique per test so they don't interfere.</summary>
public abstract class ApiTestBase : IAsyncLifetime
{
    protected readonly AppFactory Factory;
    protected readonly HttpClient Client;

    protected ApiTestBase(SqlServerFixture sql, int createPerMinute = 1_000)
    {
        Factory = new AppFactory(sql.ConnectionString, createPerMinute);
        Client = Factory.CreateNoRedirectClient();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        Client.Dispose();
        await Factory.DisposeAsync();
    }

    protected static string UniqueAlias(string prefix = "t") => $"{prefix}-{Guid.NewGuid():N}"[..20];

    protected Task<HttpResponseMessage> PostLinkAsync(object body) => Client.PostAsJsonAsync("/api/links", body);

    protected async Task<Created> CreateAsync(string url = "https://example.com/page", string? alias = null, int? expiryDays = null)
    {
        var response = await PostLinkAsync(new { url, alias = alias ?? UniqueAlias(), expiryDays });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Created>(Json))!;
    }

    protected async Task<StatsDto?> GetStatsAsync(string code, string? token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/links/{code}/stats");
        if (token is not null) request.Headers.Add("X-Manage-Token", token);
        var response = await Client.SendAsync(request);
        return response.StatusCode == HttpStatusCode.OK ? await response.Content.ReadFromJsonAsync<StatsDto>(Json) : null;
    }

    protected async Task<HttpStatusCode> DeleteAsync(string code, string? token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/links/{code}");
        if (token is not null) request.Headers.Add("X-Manage-Token", token);
        return (await Client.SendAsync(request)).StatusCode;
    }

    protected Task<HttpResponseMessage> VisitAsync(string code, string? referer = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/" + code);
        if (referer is not null) request.Headers.Add("Referer", referer);
        return Client.SendAsync(request);
    }

    protected static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
}
