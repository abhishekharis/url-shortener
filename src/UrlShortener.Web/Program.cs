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

        var response = LinkResponse.From(result.Link!, http.Request);
        return Results.Created($"/api/links/{response.Code}", response);
    })
    .RequireRateLimiting("create");

api.MapGet("/{code}", async (string code, HttpContext http, LinkService links, CancellationToken ct) =>
    await links.GetAsync(code, ct) is { } link
        ? Results.Ok(LinkResponse.From(link, http.Request))
        : Results.NotFound());

// Registered last and constrained so it never shadows pages, /api or /swagger.
app.MapGet("/{code:length(3,32)}", async (string code, LinkService links, CancellationToken ct) =>
{
    var result = await links.ResolveAsync(code, ct);
    return result.Status switch
    {
        ResolveStatus.Found => Results.Redirect(result.Url!, permanent: false), // 302 so clicks keep being counted
        ResolveStatus.Expired => Results.StatusCode(StatusCodes.Status410Gone),
        _ => Results.NotFound(),
    };
}).ExcludeFromDescription();

app.Run();

public partial class Program;
