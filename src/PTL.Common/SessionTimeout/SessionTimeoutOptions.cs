namespace PTL.Common.SessionTimeout;

/// <summary>
/// Configuration for the client-side inactivity warning shown by both web front-ends (see each
/// app's <c>_SessionTimeoutWarning.cshtml</c>/<c>session-timeout.js</c>). The auth cookie's
/// server-side idle lifetime is derived from these values (see
/// <see cref="SessionTimeoutServiceCollectionExtensions.CookieLifetime"/>), so an idle session ends
/// even when the script never runs.
/// </summary>
public sealed class SessionTimeoutOptions
{
    public const string SectionName = "SessionTimeout";

    /// <summary>How long the user may be inactive before the "Extend session?" warning appears.</summary>
    public TimeSpan InactivityWarningAfter { get; set; } = TimeSpan.FromMinutes(20);

    /// <summary>
    /// How long the warning remains visible (counting down) before the session is actively expired
    /// if the user takes no action.
    /// </summary>
    public TimeSpan ExpireAfterWarning { get; set; } = TimeSpan.FromMinutes(2);
}
