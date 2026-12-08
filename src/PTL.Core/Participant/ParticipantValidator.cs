using System.Text.RegularExpressions;

namespace PTL.Core.Participant;

// Mirrors the domain validation pattern used by CustomerValidator, SchemeValidator, and
// ContractValidator. This keeps participant rules centralized in PTL.Core and preserves
// user-friendly labels instead of exposing raw PascalCase property names in the UI.
public static partial class ParticipantValidator
{
    public const string LabCodeInvalidMessage = "Lab code is invalid or already in use";

    [GeneratedRegex(@"^[ 0-9\+\-\(\)\*\#]*$", RegexOptions.None, 1000)]
    private static partial Regex PhonePattern();

    [GeneratedRegex(@"^[0-9]{1,4}$", RegexOptions.None, 1000)]
    private static partial Regex LabCodePattern();

    private static readonly Dictionary<string, string> FieldLabels = new()
    {
        [nameof(Participant.LabCode)] = "Lab code",
        [nameof(Participant.LabName)] = "Lab name",
        [nameof(Participant.ContactName)] = "Contact name",
        [nameof(Participant.Organisation)] = "Organisation name",
        [nameof(Participant.Address1)] = "Address line 1",
        [nameof(Participant.Address2)] = "Address line 2",
        [nameof(Participant.Address3)] = "Address line 3",
        [nameof(Participant.Address4)] = "Address line 4",
        [nameof(Participant.Address5)] = "Address line 5",
        [nameof(Participant.CountryId)] = "Country",
        [nameof(Participant.Telephone)] = "Telephone",
        [nameof(Participant.Fax)] = "Fax",
        [nameof(Participant.Email)] = "Email",
        [nameof(Participant.Email2)] = "Alternative email",
        [nameof(Participant.Comments)] = "Other Packaging Requirements"
    };

    private static string Label(string field) => FieldLabels.GetValueOrDefault(field, field);

    public static ParticipantValidationResult Validate(Participant participant)
    {
        var errors = new List<ParticipantValidationError>();

        RequireNotEmpty(participant.LabCode, nameof(Participant.LabCode), errors);
        RequireNotEmpty(participant.LabName, nameof(Participant.LabName), errors);
        RequireNotEmpty(participant.ContactName, nameof(Participant.ContactName), errors);
        RequireNotEmpty(participant.Organisation, nameof(Participant.Organisation), errors);
        RequireNotEmpty(participant.Address1, nameof(Participant.Address1), errors);
        RequireNotEmpty(participant.Address2, nameof(Participant.Address2), errors);
        RequireSelected(participant.CountryId, nameof(Participant.CountryId), errors);
        RequireNotEmpty(participant.Telephone, nameof(Participant.Telephone), errors);
        RequireNotEmpty(participant.Email, nameof(Participant.Email), errors);

        if (!string.IsNullOrWhiteSpace(participant.Email) && !EmailFormat.IsValid(participant.Email))
        {
            errors.Add(new ParticipantValidationError(nameof(Participant.Email), $"{Label(nameof(Participant.Email))} must be a valid email address"));
        }

        if (!LabCodePattern().IsMatch(participant.LabCode ?? string.Empty))
        {
            errors.Add(new ParticipantValidationError(nameof(Participant.LabCode), LabCodeInvalidMessage));
        }

        MaxLength(participant.LabName, 50, nameof(Participant.LabName), errors);
        MaxLength(participant.ContactName, 50, nameof(Participant.ContactName), errors);
        MaxLength(participant.Organisation, 50, nameof(Participant.Organisation), errors);
        MaxLength(participant.Address1, 100, nameof(Participant.Address1), errors);
        MaxLength(participant.Address2, 100, nameof(Participant.Address2), errors);
        MaxLength(participant.Address3, 100, nameof(Participant.Address3), errors);
        MaxLength(participant.Address4, 100, nameof(Participant.Address4), errors);
        MaxLength(participant.Address5, 100, nameof(Participant.Address5), errors);
        MaxLength(participant.Telephone, 20, nameof(Participant.Telephone), errors);
        MatchPhonePattern(participant.Telephone, nameof(Participant.Telephone), errors);
        MaxLength(participant.Fax, 20, nameof(Participant.Fax), errors);
        MatchPhonePattern(participant.Fax, nameof(Participant.Fax), errors);
        MaxLength(participant.Email, 150, nameof(Participant.Email), errors);
        MaxLength(participant.Email2, 150, nameof(Participant.Email2), errors);
        MaxLength(participant.Comments, 2000, nameof(Participant.Comments), errors);

        // Legacy ValidateEmail2 only skips an exactly empty value.
        if (!string.IsNullOrEmpty(participant.Email2) && !EmailFormat.IsValid(participant.Email2))
        {
            errors.Add(new ParticipantValidationError(nameof(Participant.Email2), $"{Label(nameof(Participant.Email2))} must be a valid email address"));
        }

        return new ParticipantValidationResult(errors.Count == 0, errors);
    }

    private static void RequireNotEmpty(string? value, string field, List<ParticipantValidationError> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add(new ParticipantValidationError(field, $"{Label(field)} is required"));
        }
    }

    private static void MaxLength(string? value, int max, string field, List<ParticipantValidationError> errors)
    {
        if (value is not null && value.Length > max)
        {
            errors.Add(new ParticipantValidationError(field, $"{Label(field)} must not exceed {max} characters"));
        }
    }

    private static void MatchPhonePattern(string? value, string field, List<ParticipantValidationError> errors)
    {
        if (!string.IsNullOrEmpty(value) && !PhonePattern().IsMatch(value))
        {
            errors.Add(new ParticipantValidationError(field, $"{Label(field)} contains characters that are not allowed"));
        }
    }

    private static void RequireSelected(Guid value, string field, List<ParticipantValidationError> errors)
    {
        if (value == Guid.Empty)
        {
            errors.Add(new ParticipantValidationError(field, $"{Label(field)} must be selected"));
        }
    }
}
