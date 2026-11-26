using Freight.Api.Shared;

namespace Freight.Api.Tests.Accounts;

public class PhoneNumberTests
{
    [Theory]
    [InlineData("0911 23 45 67", "+251911234567")]
    [InlineData("911234567", "+251911234567")]
    [InlineData("251911234567", "+251911234567")]
    [InlineData("+251-911-234-567", "+251911234567")]
    [InlineData("0712345678", "+251712345678")]
    public void Normalize_AcceptsLocalFormats(string input, string expected)
    {
        Assert.True(PhoneNumber.TryNormalize(input, out var e164));
        Assert.Equal(expected, e164);
    }

    [Theory]
    [InlineData("0111234567")]
    [InlineData("12345")]
    [InlineData("+254711234567")]
    [InlineData("")]
    [InlineData("09112345678")]
    public void Normalize_RejectsNonEthiopianMobile(string input) => Assert.False(PhoneNumber.TryNormalize(input, out _));
}
