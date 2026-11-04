using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace UrlShortener.Web.Pages;

// Re-executed for failed POSTs too (e.g. a rate-limited form submit), so accept any method and skip antiforgery.
[IgnoreAntiforgeryToken]
public class StatusModel : PageModel
{
    public int Code { get; private set; }
    public string Heading { get; private set; } = "";
    public string Message { get; private set; } = "";

    public void OnPost(int code) => OnGet(code);

    public void OnGet(int code)
    {
        Code = code;
        (Heading, Message) = code switch
        {
            404 => ("Link not found", "That short link doesn't exist, or it was never created."),
            410 => ("Link expired", "This short link has expired and no longer redirects."),
            429 => ("Slow down", "Too many links created from your address. Try again in a minute."),
            _ => ("Something went wrong", "The request couldn't be completed."),
        };
    }
}
