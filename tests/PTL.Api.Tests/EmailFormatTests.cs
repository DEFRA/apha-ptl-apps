using PTL.Core;

namespace PTL.Api.Tests;

public class EmailFormatTests
{
    [Theory]
    [InlineData("test@example.com")]
    [InlineData("a..b@example.com")]
    [InlineData("o'neil@example.co.uk")]
    [InlineData("first_last%x@sub-domain.example.org")]
    public void IsValid_AcceptedByLegacyRegex_ReturnsTrue(string value) =>
        Assert.True(EmailFormat.IsValid(value));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a@b")]
    [InlineData("user@localhost")]
    [InlineData("user@example.c")]
    [InlineData("user+tag@example.com")]
    [InlineData("Test User <test@example.com>")]
    [InlineData("\"quoted\"@example.com")]
    [InlineData("user name@example.com")]
    [InlineData("user@example.com ")]
    [InlineData("user@@example.com")]
    public void IsValid_RejectedByLegacyRegex_ReturnsFalse(string? value) =>
        Assert.False(EmailFormat.IsValid(value));
}
