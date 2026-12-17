using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace PTL.ApiClient.Tests;

public class FrameworkCookieExtensionsTests
{
    // The framework's default for the antiforgery cookie sends no Secure flag even over HTTPS, which a scan flagged.
    private static async Task<WebApplication> StartAppAsync(bool suppressFrameOptions = false)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();

        if (suppressFrameOptions)
        {
            builder.Services.AddAntiforgery(options => options.SuppressXFrameOptionsHeader = true);
        }

        builder.Services.AddFrameworkCookieFlags();

        var app = builder.Build();
        app.MapGet("/form", (HttpContext context, IAntiforgery antiforgery) =>
        {
            antiforgery.GetAndStoreTokens(context);

            return Results.Ok();
        });
        await app.StartAsync();

        return app;
    }

    private static async Task<string> AntiforgeryCookieAsync(string scheme)
    {
        await using var app = await StartAppAsync();
        var client = app.GetTestClient();
        client.BaseAddress = new Uri($"{scheme}://localhost");

        var response = await client.GetAsync("/form");

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);

        return Assert.Single(response.Headers.GetValues("Set-Cookie"), cookie => cookie.Contains(".AspNetCore.Antiforgery.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AntiforgeryCookie_IsSecureAndHttpOnly_WhenTheRequestIsHttps()
    {
        var cookie = await AntiforgeryCookieAsync("https");

        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AntiforgeryCookie_IsHttpOnly_AndTheFormStillWorks_OverPlainHttp()
    {
        var cookie = await AntiforgeryCookieAsync("http");

        Assert.DoesNotContain("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TempDataCookie_IsHttpOnly_AndSecureWithTheRequest()
    {
        await using var app = await StartAppAsync();

        var cookie = app.Services.GetRequiredService<IOptions<CookieTempDataProviderOptions>>().Value.Cookie;

        Assert.True(cookie.HttpOnly);
        Assert.Equal(CookieSecurePolicy.SameAsRequest, cookie.SecurePolicy);
    }

    // The shared setup also turns off the antiforgery X-Frame-Options header, which the flags must not undo.
    [Fact]
    public async Task AddFrameworkCookieFlags_LeavesTheAntiforgeryOptionsAnotherRegistrationSet()
    {
        await using var app = await StartAppAsync(suppressFrameOptions: true);

        Assert.True(app.Services.GetRequiredService<IOptions<AntiforgeryOptions>>().Value.SuppressXFrameOptionsHeader);
    }

    [Fact]
    public void AddFrameworkCookieFlags_RejectsANullServiceCollection()
    {
        Assert.Throws<ArgumentNullException>(() => FrameworkCookieExtensions.AddFrameworkCookieFlags(null!));
    }
}
