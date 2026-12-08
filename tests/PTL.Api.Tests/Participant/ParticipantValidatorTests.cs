using PTL.Core.Participant;

namespace PTL.Api.Tests.Participant;

public class ParticipantValidatorTests
{
    private static PTL.Core.Participant.Participant ValidActiveParticipant() => new()
    {
        CustomerId = Guid.NewGuid(),
        SsoId = Guid.NewGuid(),
        LabCode = "1001",
        LabName = "Alpha Lab",
        LabTypeId = Guid.NewGuid(),
        ContactName = "Alice Example",
        Organisation = "Alpha Organisation",
        Address1 = "1 Sample Street",
        Address2 = "Sample District",
        CountryId = Guid.NewGuid(),
        Telephone = "01234 567890",
        Email = "alice@example.com",
        IsActive = true
    };

    [Fact]
    public void Validate_ValidParticipant_ReturnsNoErrors()
    {
        var result = ParticipantValidator.Validate(ValidActiveParticipant());

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    [Theory]
    [InlineData("LabName", 51)]
    [InlineData("ContactName", 51)]
    [InlineData("Organisation", 51)]
    [InlineData("Address1", 101)]
    [InlineData("Address2", 101)]
    [InlineData("Address3", 101)]
    [InlineData("Address4", 101)]
    [InlineData("Address5", 101)]
    [InlineData("Telephone", 21)]
    [InlineData("Fax", 21)]
    [InlineData("Email", 151)]
    [InlineData("Email2", 151)]
    [InlineData("Comments", 2001)]
    public void Validate_ValueLongerThanLegacyLimit_ReturnsLengthError(string field, int length)
    {
        var participant = ValidActiveParticipant();
        typeof(PTL.Core.Participant.Participant).GetProperty(field)!.SetValue(participant, new string('1', length));

        var result = ParticipantValidator.Validate(participant);

        Assert.Contains(result.Errors, e => e.Field == field && e.Message.Contains("must not exceed", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("LabName", 50)]
    [InlineData("Address1", 100)]
    [InlineData("Telephone", 20)]
    [InlineData("Fax", 20)]
    [InlineData("Comments", 2000)]
    public void Validate_ValueAtLegacyLimit_ReturnsNoError(string field, int length)
    {
        var participant = ValidActiveParticipant();
        typeof(PTL.Core.Participant.Participant).GetProperty(field)!.SetValue(participant, new string('1', length));

        var result = ParticipantValidator.Validate(participant);

        Assert.DoesNotContain(result.Errors, e => e.Field == field);
    }

    [Theory]
    [InlineData("Telephone")]
    [InlineData("Fax")]
    public void Validate_PhoneWithLetters_ReturnsError(string field)
    {
        var participant = ValidActiveParticipant();
        typeof(PTL.Core.Participant.Participant).GetProperty(field)!.SetValue(participant, "01234 abc");

        var result = ParticipantValidator.Validate(participant);

        Assert.Contains(result.Errors, e => e.Field == field && e.Message.Contains("not allowed", StringComparison.Ordinal));
    }

    [Fact]
    public void Validate_PhoneWithLegacyPunctuation_ReturnsNoError()
    {
        var participant = ValidActiveParticipant();
        participant.Telephone = "+44 (0)1234 567-89*#";
        participant.Fax = string.Empty;

        var result = ParticipantValidator.Validate(participant);

        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("12345")]
    [InlineData("LAB-1")]
    [InlineData("12 4")]
    public void Validate_LabCodeNotOneToFourDigits_ReturnsError(string labCode)
    {
        var participant = ValidActiveParticipant();
        participant.LabCode = labCode;

        var result = ParticipantValidator.Validate(participant);

        Assert.Contains(result.Errors, e => e.Field == "LabCode" && e.Message == ParticipantValidator.LabCodeInvalidMessage);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("0042")]
    [InlineData("9999")]
    public void Validate_LabCodeOneToFourDigits_ReturnsNoError(string labCode)
    {
        var participant = ValidActiveParticipant();
        participant.LabCode = labCode;

        var result = ParticipantValidator.Validate(participant);

        Assert.DoesNotContain(result.Errors, e => e.Field == "LabCode");
    }

    [Theory]
    [InlineData("LabCode")]
    [InlineData("LabName")]
    [InlineData("ContactName")]
    [InlineData("Organisation")]
    [InlineData("Address1")]
    [InlineData("Address2")]
    [InlineData("CountryId")]
    [InlineData("Telephone")]
    [InlineData("Email")]
    public void Validate_MissingRequiredField_ReturnsError(string field)
    {
        var participant = ValidActiveParticipant();

        switch (field)
        {
            case "LabCode":
                participant.LabCode = string.Empty;
                break;
            case "LabName":
                participant.LabName = string.Empty;
                break;
            case "ContactName":
                participant.ContactName = string.Empty;
                break;
            case "Organisation":
                participant.Organisation = string.Empty;
                break;
            case "Address1":
                participant.Address1 = string.Empty;
                break;
            case "Address2":
                participant.Address2 = string.Empty;
                break;
            case "CountryId":
                participant.CountryId = Guid.Empty;
                break;
            case "Telephone":
                participant.Telephone = string.Empty;
                break;
            case "Email":
                participant.Email = string.Empty;
                break;
        }

        var result = ParticipantValidator.Validate(participant);

        Assert.Contains(result.Errors, e => e.Field == field);
    }

    [Fact]
    public void Validate_InvalidEmailFormat_ReturnsError()
    {
        var participant = ValidActiveParticipant();
        participant.Email = "not-an-email";

        var result = ParticipantValidator.Validate(participant);

        Assert.Contains(result.Errors, e => e.Field == "Email");
    }

    [Fact]
    public void Validate_InvalidAlternativeEmailFormat_ReturnsError()
    {
        var participant = ValidActiveParticipant();
        participant.Email2 = "not-an-email";

        var result = ParticipantValidator.Validate(participant);

        Assert.Contains(result.Errors, e => e.Field == "Email2");
    }

    [Theory]
    [InlineData("a@b")]
    [InlineData("user@example.c")]
    [InlineData("user+tag@example.com")]
    [InlineData("Test User <test@example.com>")]
    public void Validate_EmailRejectedByLegacyRegex_ReturnsErrorsForBothEmails(string email)
    {
        var participant = ValidActiveParticipant();
        participant.Email = email;
        participant.Email2 = email;

        var result = ParticipantValidator.Validate(participant);

        Assert.Contains(result.Errors, e => e.Field == "Email");
        Assert.Contains(result.Errors, e => e.Field == "Email2");
    }

    [Fact]
    public void Validate_ValidAlternativeEmail_ReturnsNoError()
    {
        var participant = ValidActiveParticipant();
        participant.Email2 = "alice.alt@example.com";

        var result = ParticipantValidator.Validate(participant);

        Assert.True(result.IsValid);
    }
}
