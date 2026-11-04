using Microsoft.EntityFrameworkCore;
using UrlShortener.Core;
using UrlShortener.Infrastructure;

namespace UrlShortener.Web;

/// <param name="ExpiryDays">Days until the link expires. Omit for the default (30); send 0 for "never".</param>
public record CreateLinkRequest(string? Url, string? Alias, int? ExpiryDays)
{
    public const int DefaultExpiryDays = 30;
}

public record LinkResponse(string Code, string ShortUrl, string OriginalUrl, DateTime CreatedAt, DateTime? ExpiresAt, long ClickCount)
{
    public static LinkResponse From(Link link, HttpRequest request) =>
        new(link.Code, ShortUrlFor(link.Code, request), link.OriginalUrl, link.CreatedAt, link.ExpiresAt, link.ClickCount);

    public static string ShortUrlFor(string code, HttpRequest request) =>
        $"{request.Scheme}://{request.Host}/{code}";

    public static string ManageUrlFor(string code, string token, HttpRequest request) =>
        $"{request.Scheme}://{request.Host}/stats/{code}?token={token}";
}

/// <summary>Returned once at creation: the manage token is never retrievable afterwards.</summary>
public record CreatedLinkResponse(
    string Code, string ShortUrl, string OriginalUrl, DateTime CreatedAt, DateTime? ExpiresAt, long ClickCount,
    string ManageToken, string ManageUrl);

public record StatsResponse(
    string Code, string OriginalUrl, bool IsActive, long TotalClicks,
    IReadOnlyList<DayCount> Daily, IReadOnlyList<ReferrerCount> TopReferrers);

public static class StartupExtensions
{
    /// <summary>Applies pending migrations, retrying while SQL Server is still starting (e.g. in docker compose).</summary>
    public static async Task MigrateDatabaseAsync(this WebApplication app)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var scope = app.Services.CreateScope();
                await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
                return;
            }
            catch (Exception ex) when (attempt < 15)
            {
                app.Logger.LogWarning("Database not ready (attempt {Attempt}): {Message}", attempt, ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(4));
            }
        }
    }
}
