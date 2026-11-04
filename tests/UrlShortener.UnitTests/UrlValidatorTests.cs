using UrlShortener.Core;

namespace UrlShortener.UnitTests;

public class UrlValidatorTests
{
    [Theory]
    [InlineData("https://example.com")]
    [InlineData("http://example.com/path?q=1#frag")]
    [InlineData("  https://example.com/trimmed  ")]
    [InlineData("HTTPS://EXAMPLE.COM/Upper")]
    public void TryNormalizeUrl_AcceptsHttpAndHttps(string input)
    {
        Assert.True(UrlValidator.TryNormalizeUrl(input, "short.test", out var uri, out var error));
        Assert.NotNull(uri);
        Assert.Null(error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("example.com")]
    [InlineData("/relative/path")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    [InlineData("ftp://example.com/file")]
    [InlineData("file:///etc/passwd")]
    public void TryNormalizeUrl_RejectsNonHttpUrls(string? input)
    {
        Assert.False(UrlValidator.TryNormalizeUrl(input, "short.test", out var uri, out var error));
        Assert.Null(uri);
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void TryNormalizeUrl_RejectsUrlsOverMaxLength()
    {
        var url = "https://example.com/" + new string('a', UrlValidator.MaxUrlLength);
        Assert.False(UrlValidator.TryNormalizeUrl(url, null, out _, out var error));
        Assert.Contains("too long", error);
    }

    [Theory]
    [InlineData("https://short.test/abc")]
    [InlineData("https://SHORT.TEST/abc")]
    public void TryNormalizeUrl_RejectsLinksToOwnHost(string input)
    {
        Assert.False(UrlValidator.TryNormalizeUrl(input, "short.test", out _, out var error));
        Assert.Contains("this service", error);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("my-link")]
    [InlineData("My_Link_2")]
    [InlineData("a1b2c3d4e5f6g7h8i9j0k1l2m3n4o5p6")] // 32 chars
    public void TryValidateAlias_AcceptsValidAliases(string alias)
    {
        Assert.True(UrlValidator.TryValidateAlias(alias, out var error));
        Assert.Null(error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ab")]
    [InlineData("has space")]
    [InlineData("slash/inside")]
    [InlineData("dot.dot")]
    [InlineData("a1b2c3d4e5f6g7h8i9j0k1l2m3n4o5p6q")] // 33 chars
    public void TryValidateAlias_RejectsInvalidAliases(string? alias)
    {
        Assert.False(UrlValidator.TryValidateAlias(alias, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Theory]
    [InlineData("api")]
    [InlineData("Swagger")]
    [InlineData("ADMIN")]
    [InlineData("stats")]
    public void TryValidateAlias_RejectsReservedAliasesCaseInsensitively(string alias)
    {
        Assert.False(UrlValidator.TryValidateAlias(alias, out var error));
        Assert.Contains("reserved", error);
    }
}
