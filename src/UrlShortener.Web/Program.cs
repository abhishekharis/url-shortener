using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using UrlShortener.Core;
using UrlShortener.Infrastructure;
using UrlShortener.Web;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddDbContext<AppDbContext>(o =>
    o.UseSqlServer(builder.Configuration.GetConnectionString("Default")));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<ILinkRepository, LinkRepository>();
builder.Services.AddScoped<LinkService>();
builder.Services.AddSingleton<ClickQueue>();
builder.Services.AddHostedService<ClickRecorder>();

// Only POSTs (link creation) are limited; page views and redirects are not.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("create", ctx =>
        HttpMethods.IsPost(ctx.Request.Method)
            ? RateLimitPartition.GetFixedWindowLimiter(
                ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) })
            : RateLimitPartition.GetNoLimiter("none"));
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

app.UseSwagger();
app.UseSwaggerUI();

// Friendly error pages for browsers; /api responses keep their plain status codes.
app.UseWhen(ctx => !ctx.Request.Path.StartsWithSegments("/api"),
    branch => branch.UseStatusCodePagesWithReExecute("/status/{0}"));
app.UseRouting();
app.UseRateLimiter();

app.MapStaticAssets();
app.MapRazorPages().WithStaticAssets();

var api = app.MapGroup("/api/links").WithTags("Links");

api.MapPost("/", async (CreateLinkRequest req, HttpContext http, LinkService links, CancellationToken ct) =>
    {
        var result = await links.CreateAsync(req.Url, req.Alias, req.ExpiryDays, http.Request.Host.Host, ct);
        if (!result.Succeeded) return Results.BadRequest(new { error = result.Error });

        var link = result.Link!;
        var token = result.ManageToken!;
        var response = new CreatedLinkResponse(
            link.Code, LinkResponse.ShortUrlFor(link.Code, http.Request), link.OriginalUrl,
            link.CreatedAt, link.ExpiresAt, link.ClickCount,
            token, LinkResponse.ManageUrlFor(link.Code, token, http.Request));
        return Results.Created($"/api/links/{response.Code}", response);
    })
    .RequireRateLimiting("create");

api.MapGet("/{code}", async (string code, HttpContext http, LinkService links, CancellationToken ct) =>
    await links.GetAsync(code, ct) is { } link
        ? Results.Ok(LinkResponse.From(link, http.Request))
        : Results.NotFound());

const string ManageTokenHeader = "X-Manage-Token";

// Stats and deletion need the manage token returned at creation. A wrong token looks the same as a missing link.
api.MapGet("/{code}/stats", async (string code, HttpContext http, LinkService links, CancellationToken ct) =>
{
    if (await links.AuthorizeAsync(code, http.Request.Headers[ManageTokenHeader], ct) is not { } link)
        return Results.NotFound();

    var stats = await links.GetStatsAsync(link, ct);
    return Results.Ok(new StatsResponse(link.Code, link.OriginalUrl, link.IsActive, stats.TotalClicks, stats.Daily, stats.TopReferrers));
});

api.MapDelete("/{code}", async (string code, HttpContext http, LinkService links, CancellationToken ct) =>
{
    if (await links.AuthorizeAsync(code, http.Request.Headers[ManageTokenHeader], ct) is not { } link)
        return Results.NotFound();

    await links.DeactivateAsync(link, ct);
    return Results.NoContent();
});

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
}).ExcludeFromDescription();

app.Run();

public partial class Program;
