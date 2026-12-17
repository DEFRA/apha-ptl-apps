using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace PTL.ApiClient;

/// <summary>
/// Sets the flags of the cookies ASP.NET Core itself issues, which the application does not otherwise configure: the antiforgery
/// cookie and the TempData cookie.
/// </summary>
public static class FrameworkCookieExtensions
{
    /// <summary>
    /// Makes the antiforgery and TempData cookies <c>HttpOnly</c>, and <c>Secure</c> whenever the request is HTTPS. The antiforgery
    /// cookie's default never sends <c>Secure</c>, even over HTTPS, so a scan flagged it. The app runs behind a load balancer that
    /// terminates TLS, and trusts its <c>X-Forwarded-Proto</c> header, so every deployed request counts as HTTPS. "Same as request" is
    /// used in place of "always" because the antiforgery system throws on a form page requested over plain HTTP when it is told the
    /// cookie must always be <c>Secure</c>, which would turn a missing forwarded header into server errors; it also keeps local
    /// development over plain HTTP working.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddFrameworkCookieFlags(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddAntiforgery(options =>
        {
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        });
        services.Configure<CookieTempDataProviderOptions>(options =>
        {
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        });

        return services;
    }
}
