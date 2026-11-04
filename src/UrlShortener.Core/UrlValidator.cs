using System.Text.RegularExpressions;

namespace UrlShortener.Core;

public static partial class UrlValidator
{
    public const int MaxUrlLength = 2048;

    private static readonly HashSet<string> ReservedAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        "api", "swagger", "admin", "stats", "error", "health", "static", "lib", "css", "js", "favicon"
    };

    [GeneratedRegex("^[A-Za-z0-9_-]{3,32}$")]
    private static partial Regex AliasPattern();

    /// <summary>Accepts only absolute http(s) URLs that do not point back at this service.</summary>
    public static bool TryNormalizeUrl(string? input, string? ownHost, out Uri? uri, out string? error)
    {
        uri = null;
        input = input?.Trim();

        if (string.IsNullOrEmpty(input)) { error = "Enter a URL to shorten."; return false; }
        if (input.Length > MaxUrlLength) { error = $"URL is too long (max {MaxUrlLength} characters)."; return false; }

        if (!Uri.TryCreate(input, UriKind.Absolute, out var parsed)
            || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
        {
            error = "Only absolute http:// or https:// URLs are allowed.";
            return false;
        }

        if (ownHost is not null && string.Equals(parsed.Host, ownHost, StringComparison.OrdinalIgnoreCase))
        {
            error = "You can't shorten a link that points to this service.";
            return false;
        }

        uri = parsed;
        error = null;
        return true;
    }

    public static bool TryValidateAlias(string? alias, out string? error)
    {
        if (!AliasPattern().IsMatch(alias ?? ""))
        {
            error = "Alias must be 3-32 characters: letters, numbers, '-' or '_'.";
            return false;
        }
        if (ReservedAliases.Contains(alias!))
        {
            error = "That alias is reserved.";
            return false;
        }
        error = null;
        return true;
    }
}
