using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using UrlShortener.Core;

namespace UrlShortener.Web.Pages;

public class StatsModel(LinkService links, TimeProvider clock) : PageModel
{
    public Link Link { get; private set; } = null!;
    public LinkStats Stats { get; private set; } = null!;
    public string Token { get; private set; } = "";
    public string ShortUrl { get; private set; } = "";

    public string Status =>
        !Link.IsActive ? "deactivated"
        : Link.ExpiresAt is { } exp && exp <= clock.GetUtcNow().UtcDateTime ? "expired"
        : "active";

    public async Task<IActionResult> OnGetAsync(string code, string? token, CancellationToken ct) =>
        await LoadAsync(code, token, ct) ? Page() : NotFound();

    public async Task<IActionResult> OnPostDeactivateAsync(string code, string? token, CancellationToken ct)
    {
        // Authorize again: the form post carries the token in the query string, same as the page.
        if (await links.AuthorizeAsync(code, token, ct) is not { } link) return NotFound();

        await links.DeactivateAsync(link, ct);
        return RedirectToPage(new { code, token });
    }

    private async Task<bool> LoadAsync(string code, string? token, CancellationToken ct)
    {
        // A wrong token is indistinguishable from a missing link.
        if (await links.AuthorizeAsync(code, token, ct) is not { } link) return false;

        Link = link;
        Token = token!;
        ShortUrl = LinkResponse.ShortUrlFor(link.Code, Request);
        Stats = await links.GetStatsAsync(link, ct);
        return true;
    }
}
