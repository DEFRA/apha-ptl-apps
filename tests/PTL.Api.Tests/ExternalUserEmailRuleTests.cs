using PTL.Core.TestConsultant;
using PTL.Core.Viewer;

namespace PTL.Api.Tests;

public class ExternalUserEmailRuleTests
{
    [Theory]
    [InlineData("o'neil@example.com")]
    [InlineData("user@example.museum")]
    [InlineData("user@example.c1")]
    [InlineData("a..b@example.com")]
    public void Validate_AcceptedByLegacyRegex_HasNoEmailError(string email)
    {
        Assert.True(ViewerValidator.Validate("Jane", email).IsValid);
        Assert.True(ExternalTestConsultantValidator.Validate("Jane", email).IsValid);
    }

    [Theory]
    [InlineData("a@b")]
    [InlineData("user@example.c")]
    [InlineData("user+tag@example.com")]
    [InlineData("Test User <test@example.com>")]
    public void Validate_RejectedByLegacyRegex_ReturnsEmailError(string email)
    {
        Assert.Contains(ViewerValidator.Validate("Jane", email).Errors, e => e.Field == "Email");
        Assert.Contains(ExternalTestConsultantValidator.Validate("Jane", email).Errors, e => e.Field == "Email");
    }
}
