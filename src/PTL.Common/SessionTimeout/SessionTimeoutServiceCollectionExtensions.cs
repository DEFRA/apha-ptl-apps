using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace PTL.Common.SessionTimeout;

public static class SessionTimeoutServiceCollectionExtensions
{
    /// <summary>
    /// Binds and validates the <c>SessionTimeout</c> section for the inactivity warning (a bad value stops startup) and
    /// sets the auth cookie's server-side idle lifetime from it.
    /// </summary>
    public static IServiceCollection AddPtlSessionTimeout(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<SessionTimeoutOptions>()
            .Bind(configuration.GetSection(SessionTimeoutOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<SessionTimeoutOptions>, SessionTimeoutOptionsValidator>();

        services.AddOptions<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme)
            .Configure<IOptions<SessionTimeoutOptions>>((cookie, timeout) => cookie.ExpireTimeSpan = CookieLifetime(timeout.Value));

        return services;
    }

    // Doubled because a sliding cookie is only re-issued after half its lifetime, so the server never expires a session
    // before the client-side warning has run its course.
    public static TimeSpan CookieLifetime(SessionTimeoutOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return 2 * (options.InactivityWarningAfter + options.ExpireAfterWarning);
    }
}
