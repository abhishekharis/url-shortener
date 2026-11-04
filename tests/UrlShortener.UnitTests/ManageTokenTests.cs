using UrlShortener.Core;

namespace UrlShortener.UnitTests;

public class ManageTokenTests
{
    [Fact]
    public void Generate_ProducesUrlSafeUniqueTokens()
    {
        var tokens = Enumerable.Range(0, 1_000).Select(_ => ManageToken.Generate()).ToList();

        Assert.Equal(1_000, tokens.Distinct().Count());
        Assert.All(tokens, t =>
        {
            Assert.True(t.Length >= 32);
            Assert.Matches("^[A-Za-z0-9_-]+$", t); // safe in a query string without encoding
        });
    }

    [Fact]
    public void Hash_IsDeterministicHexAndDiffersFromToken()
    {
        var token = ManageToken.Generate();

        Assert.Equal(ManageToken.Hash(token), ManageToken.Hash(token));
        Assert.Equal(64, ManageToken.Hash(token).Length);
        Assert.NotEqual(token, ManageToken.Hash(token));
    }

    [Fact]
    public void Verify_AcceptsMatchingTokenOnly()
    {
        var token = ManageToken.Generate();
        var hash = ManageToken.Hash(token);

        Assert.True(ManageToken.Verify(token, hash));
        Assert.False(ManageToken.Verify(token + "x", hash));
        Assert.False(ManageToken.Verify(ManageToken.Generate(), hash));
    }

    [Theory]
    [InlineData(null, "abc")]
    [InlineData("", "abc")]
    [InlineData("abc", null)]
    [InlineData("abc", "")]
    public void Verify_RejectsMissingValues(string? token, string? hash) =>
        Assert.False(ManageToken.Verify(token, hash));
}
