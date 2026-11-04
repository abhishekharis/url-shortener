using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using UrlShortener.Core;

namespace UrlShortener.Web.Pages;

[EnableRateLimiting("create")]
public class IndexModel(LinkService links) : PageModel
{
    public static readonly (int Days, string Label)[] ExpiryOptions =
    [
        (1, "In 1 day"), (7, "In 7 days"), (30, "In 30 days"), (0, "Never"),
    ];

    [BindProperty] public new string? Url { get; set; }
    [BindProperty] public string? Alias { get; set; }
    [BindProperty] public int ExpiryDays { get; set; } = 30;

    public Link? Created { get; private set; }
    public string? Error { get; private set; }
    public string? ShortUrl { get; private set; }

    /// <summary>Private stats/delete link. Only available on the page shown right after creation.</summary>
    public string? ManageUrl { get; private set; }

    /// <summary>JSON for site.js to add the new link to the recent list. `<` is escaped so it can't close the script tag.</summary>
    public string CreatedJson => JsonSerializer.Serialize(
        new { code = Created!.Code, shortUrl = ShortUrl, url = Created.OriginalUrl, manageUrl = ManageUrl }).Replace("<", "\\u003c");

    /// <summary>Shows the result of a just-created link (reached via the post/redirect/get below).</summary>
    public async Task OnGetAsync(string? created, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(created)) return;

        Created = await links.GetAsync(created, ct);
        if (Created is null) return;

        ShortUrl = LinkResponse.ShortUrlFor(Created.Code, Request);
        // The plain token only exists for this one redirect (TempData is read-once), so a refresh won't show it again.
        if (TempData["ManageToken"] is string token)
            ManageUrl = LinkResponse.ManageUrlFor(Created.Code, token, Request);
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var result = await links.CreateAsync(Url, Alias, ExpiryDays, Request.Host.Host, ct);
        if (!result.Succeeded)
        {
            Error = result.Error;
            return Page();
        }

        // Redirect so refreshing the page doesn't resubmit the form and create a duplicate link.
        TempData["ManageToken"] = result.ManageToken;
        return RedirectToPage(new { created = result.Link!.Code });
    }
}
