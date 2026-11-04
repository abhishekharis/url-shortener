using System.Threading.RateLimiting;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;
using Microsoft.Extensions.Caching.Memory;
using UrlShortener.Core;
using UrlShortener.Infrastructure;
using UrlShortener.Web;

var builder = WebApplication.CreateBuilder(args);

// One JSON object per log line in deployed environments: App Service / Application Insights can index the fields.
if (!builder.Environment.IsDevelopment())
{
    builder.Logging.ClearProviders();
    builder.Logging.AddJsonConsole();
}

// Telemetry to Application Insights, only when Azure provides a connection string (never in local dev or tests).
if (!string.IsNullOrEmpty(builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]))
    builder.Services.AddOpenTelemetry().UseAzureMonitor();

// Antiforgery cookies and the one-time manage-link TempData are encrypted with these keys. By default they live in
// memory, so every restart/redeploy would invalidate them; point KeysPath at persistent storage (App Service: /home).
if (builder.Configuration["DataProtection:KeysPath"] is { Length: > 0 } keysPath)
{
    builder.Services.AddDataProtection()
        .SetApplicationName("UrlShortener")
        .PersistKeysToFileSystem(new DirectoryInfo(keysPath));
}

builder.Services.AddRazorPages();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(o => o.SwaggerDoc("v1", new OpenApiInfo
{
    Title = "Shorty API",
    Version = "v1",
    Description = "Anonymous URL shortener. Creating a link returns a one-time manageToken; send it in the " +
                  "X-Manage-Token header to read stats or deactivate that link.",
}));

// Read configuration from the built host (not `builder.Configuration`) so integration tests can override it.
builder.Services.AddDbContext<AppDbContext>((sp, o) =>
    o.UseSqlServer(sp.GetRequiredService<IConfiguration>().GetConnectionString("Default")));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddMemoryCache();
builder.Services.AddScoped<LinkRepository>();
builder.Services.AddScoped<ILinkRepository>(sp =>
    new CachingLinkRepository(sp.GetRequiredService<LinkRepository>(), sp.GetRequiredService<IMemoryCache>()));
builder.Services.AddScoped<LinkService>();
builder.Services.AddSingleton<ClickQueue>();
builder.Services.AddHostedService<ClickRecorder>();
builder.Services.AddHostedService<ExpiredLinkCleaner>();
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");

builder.Services.AddRateLimiter(_ => { });
builder.Services.AddOptions<RateLimiterOptions>().Configure<IConfiguration>((options, config) =>
{
    var createPerMinute = config.GetValue("RateLimits:CreatePerMinute", 10);
    var redirectPerMinute = config.GetValue("RateLimits:RedirectPerMinute", 300);
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    // Only POSTs (link creation) are limited; page views are not.
    options.AddPolicy("create", ctx =>
        HttpMethods.IsPost(ctx.Request.Method)
            ? RateLimitPartition.GetFixedWindowLimiter(
                ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = createPerMinute, Window = TimeSpan.FromMinutes(1) })
            : RateLimitPartition.GetNoLimiter("none"));

    // Redirects are cheap and cached, so the limit is generous; it only stops one address hammering the service.
    options.AddPolicy("redirect", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = redirectPerMinute, Window = TimeSpan.FromMinutes(1) }));
});

// App Service / reverse proxies terminate TLS, so trust X-Forwarded-* for scheme, host and client IP.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.All;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

var app = builder.Build();

await app.MigrateDatabaseAsync();

app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["X-Frame-Options"] = "DENY";
    // The stats URL carries a secret token, so never send it onward as a Referer.
    h["Referrer-Policy"] = "no-referrer";
    // Swagger UI relies on inline scripts and styles, so the strict policy covers everything else.
    if (!ctx.Request.Path.StartsWithSegments("/swagger"))
    {
        h["Content-Security-Policy"] =
            "default-src 'self'; style-src 'self'; style-src-attr 'unsafe-inline'; img-src 'self' data:; " +
            "base-uri 'self'; form-action 'self'; frame-ancestors 'none'";
    }
    await next();
});

app.UseSwagger();
app.UseSwaggerUI();

// Friendly error pages for browsers; /api responses keep their plain status codes.
app.UseWhen(ctx => !ctx.Request.Path.StartsWithSegments("/api"),
    branch => branch.UseStatusCodePagesWithReExecute("/status/{0}"));
app.UseRouting();
app.UseRateLimiter();

app.MapHealthChecks("/health");
app.MapStaticAssets();
app.MapRazorPages().WithStaticAssets();

var api = app.MapGroup("/api/links").WithTags("Links");

api.MapPost("/", async (CreateLinkRequest req, HttpContext http, LinkService links, CancellationToken ct) =>
    {
        var result = await links.CreateAsync(req.Url, req.Alias, req.ExpiryDays ?? CreateLinkRequest.DefaultExpiryDays, http.Request.Host.Host, ct);
        if (!result.Succeeded) return Results.BadRequest(new { error = result.Error });

        var link = result.Link!;
        var token = result.ManageToken!;
        var response = new CreatedLinkResponse(
            link.Code, LinkResponse.ShortUrlFor(link.Code, http.Request), link.OriginalUrl,
            link.CreatedAt, link.ExpiresAt, link.ClickCount,
            token, LinkResponse.ManageUrlFor(link.Code, token, http.Request));
        return Results.Created($"/api/links/{response.Code}", response);
    })
    .RequireRateLimiting("create")
    .WithSummary("Create a short link")
    .WithDescription("Omit expiryDays for the 30-day default, send 0 for a link that never expires. " +
                     "The response includes manageToken and manageUrl, which are never shown again.")
    .Produces<CreatedLinkResponse>(StatusCodes.Status201Created)
    .Produces(StatusCodes.Status400BadRequest)
    .Produces(StatusCodes.Status429TooManyRequests);

api.MapGet("/{code}", async (string code, HttpContext http, LinkService links, CancellationToken ct) =>
        await links.GetAsync(code, ct) is { } link
            ? Results.Ok(LinkResponse.From(link, http.Request))
            : Results.NotFound())
    .WithSummary("Get public details of a link")
    .Produces<LinkResponse>()
    .Produces(StatusCodes.Status404NotFound);

const string ManageTokenHeader = "X-Manage-Token";

// Stats and deletion need the manage token returned at creation. A wrong token looks the same as a missing link.
api.MapGet("/{code}/stats", async (string code, HttpContext http, LinkService links, CancellationToken ct) =>
{
    if (await links.AuthorizeAsync(code, http.Request.Headers[ManageTokenHeader], ct) is not { } link)
        return Results.NotFound();

    var stats = await links.GetStatsAsync(link, ct);
    return Results.Ok(new StatsResponse(link.Code, link.OriginalUrl, link.IsActive, stats.TotalClicks, stats.Daily, stats.TopReferrers));
})
.WithSummary("Get click statistics (requires X-Manage-Token)")
.WithDescription("Total clicks, clicks per day for the last 30 days, and top referrer hosts.")
.Produces<StatsResponse>()
.Produces(StatusCodes.Status404NotFound);

api.MapDelete("/{code}", async (string code, HttpContext http, LinkService links, CancellationToken ct) =>
{
    if (await links.AuthorizeAsync(code, http.Request.Headers[ManageTokenHeader], ct) is not { } link)
        return Results.NotFound();

    await links.DeactivateAsync(link, ct);
    return Results.NoContent();
})
.WithSummary("Deactivate a link (requires X-Manage-Token)")
.WithDescription("The short link stops redirecting. The alias stays reserved.")
.Produces(StatusCodes.Status204NoContent)
.Produces(StatusCodes.Status404NotFound);

// Registered last and constrained so it never shadows pages, /api or /swagger.
app.MapGet("/{code:length(3,32)}", async (
    string code, HttpContext http, LinkService links, ClickQueue clicks, TimeProvider clock,
    IConfiguration config, CancellationToken ct) =>
{
    var result = await links.ResolveAsync(code, ct);
    switch (result.Status)
    {
        case ResolveStatus.Found:
            // Recorded off the request path by ClickRecorder; redirect latency doesn't include the insert.
            clicks.TryEnqueue(ClickEvents.From(result.LinkId, http, clock, config["Clicks:IpHashSalt"] ?? ""));
            return Results.Redirect(result.Url!, permanent: false); // 302 so every click reaches us
        case ResolveStatus.Expired:
            return Results.StatusCode(StatusCodes.Status410Gone);
        default:
            return Results.NotFound();
    }
}).ExcludeFromDescription().RequireRateLimiting("redirect");

app.Run();

public partial class Program;
