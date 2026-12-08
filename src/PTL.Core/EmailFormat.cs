using System.Text.RegularExpressions;

namespace PTL.Core;

// Legacy GlobalResources.EmailRegEx - the one email rule every legacy business object applies.
public static partial class EmailFormat
{
    [GeneratedRegex(@"^[a-zA-Z0-9'._%-]+@[a-zA-Z0-9.-]+\.[a-zA-Z0-9-]{2,}$", RegexOptions.None, 1000)]
    private static partial Regex Pattern();

    public static bool IsValid(string? value) => value is not null && Pattern().IsMatch(value);
}
