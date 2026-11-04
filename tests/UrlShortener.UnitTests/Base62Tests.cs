using UrlShortener.Core;

namespace UrlShortener.UnitTests;

public class Base62Tests
{
    [Theory]
    [InlineData(0, "0")]
    [InlineData(9, "9")]
    [InlineData(10, "A")]
    [InlineData(35, "Z")]
    [InlineData(36, "a")]
    [InlineData(61, "z")]
    [InlineData(62, "10")]
    [InlineData(916_132_832, "100000")] // 62^5
    public void Encode_ReturnsExpectedString(long value, string expected) =>
        Assert.Equal(expected, Base62.Encode(value));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(61)]
    [InlineData(62)]
    [InlineData(123_456_789)]
    [InlineData(long.MaxValue)]
    public void Decode_ReversesEncode(long value) =>
        Assert.Equal(value, Base62.Decode(Base62.Encode(value)));

    [Fact]
    public void Encode_RejectsNegativeValues() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Base62.Encode(-1));

    [Theory]
    [InlineData("ab-c")]
    [InlineData("a b")]
    [InlineData("é")]
    public void Decode_RejectsInvalidCharacters(string text) =>
        Assert.Throws<FormatException>(() => Base62.Decode(text));

    [Fact]
    public void Decode_RejectsEmpty() =>
        Assert.Throws<ArgumentException>(() => Base62.Decode(""));

    [Fact]
    public void Encode_ProducesUniqueCodesForConsecutiveIds()
    {
        var codes = Enumerable.Range(1, 10_000).Select(i => Base62.Encode(i)).ToHashSet();
        Assert.Equal(10_000, codes.Count);
    }
}
