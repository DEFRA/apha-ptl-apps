using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PTL.Common.Correlation;
using PTL.Common.Health;
using PTL.Common.Security;
using Serilog;
using Serilog.Formatting.Compact;

namespace PTL.ApiClient;

/// <summary>
/// Shared Program.cs bootstrap for every PTL Razor web front-end (PTL.InternalWeb,
/// PTL.ExternalWeb, ...) - identical for each, so it lives here rather than being
/// duplicated per app.
/// </summary>
public static class PtlWebApplicationExtensions
{
    // Every script, style, image, font and fetch is served by the app itself; inline scripts run only with this request's
    // nonce. style-src keeps 'unsafe-inline' because TinyMCE cannot format content without inline styles. form-action is
    // left out because sign-out posts and is then redirected to Entra ID / CIDM.
    public static string ContentSecurityPolicy(string nonce) =>
        $"default-src 'self'; script-src 'self' 'nonce-{nonce}'; style-src 'self' 'unsafe-inline'; " +
        "img-src 'self' data:; font-src 'self' data:; connect-src 'self'; object-src 'none'; " +
        "base-uri 'self'; frame-ancestors 'none'";

    public static WebApplicationBuilder AddPtlWebFrontEnd(this WebApplicationBuilder builder)
    {
        // Structured JSON to stdout only - ECS/Fargate storage is ephemeral, so no file sinks. The
        // awslogs driver on the container picks stdout/stderr up and ships it to CloudWatch Logs.
        builder.Host.UseSerilog((context, services, configuration) => configuration
            .ReadFrom.Configuration(context.Configuration)
            .Enrich.FromLogContext()
            .Enrich.WithMachineName()
            .Enrich.WithEnvironmentName()
            .WriteTo.Console(new CompactJsonFormatter()));

        builder.Services.AddControllersWithViews(options =>
        {
            // Default is false, which means ASP.NET Core skips a model's IValidatableObject.Validate()
            // entirely whenever any of its own properties fail attribute-based validation (e.g. [Required]) -
            // this is what made Customer/Participant/Contract/Scheme form validation appear "sequential"
            // (only the first failing [Required] property showed; the IValidatableObject-driven business
            // rule errors only appeared once every attribute-based validation had been fixed one at a time).
            options.ValidateComplexTypesIfChildValidationFails = true;

            // Default is "The value '{0}' is not valid for {1}." using the raw property name - replace
            // with a friendlier message using the field's [Display(Name)] where one is set.
            options.ModelBindingMessageProvider.SetAttemptedValueIsInvalidAccessor(
                (_, field) => $"Enter a valid value for {field}");

            // A blank/unparsable number (e.g. an empty or non-numeric decimal field) hits these two
            // accessors instead of AttemptedValueIsInvalidAccessor above - without overriding them too,
            // leaving a numeric field empty shows a different, more technical message ("The value ''
            // is invalid.") than typing letters into it does. Same friendly wording for all three.
            options.ModelBindingMessageProvider.SetValueMustNotBeNullAccessor(
                field => $"Enter a valid value for {field}");
            options.ModelBindingMessageProvider.SetValueMustBeANumberAccessor(
                field => $"Enter a valid value for {field}");
        });
        // Also enable Razor Pages (some projects in the solution use Razor Pages)
        builder.Services.AddRazorPages();

        builder.Services.AddHsts(options => options.MaxAge = TimeSpan.FromDays(365));

        // X-Frame-Options: DENY is set on every response below; antiforgery would add a second, SAMEORIGIN value to form pages.
        builder.Services.AddAntiforgery(options => options.SuppressXFrameOptionsHeader = true);

        // The antiforgery and TempData cookies are HttpOnly and Secure whenever the request is HTTPS.
        builder.Services.AddFrameworkCookieFlags();

        // Typed client for calling PTL.Api, shared with other web front-ends via the PTL.ApiClient library.
        builder.Services.AddPtlApiClient(builder.Configuration);

        // Allow views to be located under Features/{Controller}/Views and Features/Shared
        builder.Services.Configure<RazorViewEngineOptions>(options =>
        {
            options.ViewLocationFormats.Insert(0, "/Features/{1}/Views/{0}.cshtml");
            options.ViewLocationFormats.Insert(1, "/Features/Shared/{0}.cshtml");
        });

        // Authentication scheme registration is deliberately NOT done here - each app's identity
        // provider is different (see AddPtlDefaultCookieAuthentication / PTL.Auth.Cidm's
        // AddCidmAuthentication), and a scheme can only be registered once per app.

        return builder;
    }

    /// <summary>
    /// Registers the plain username/password cookie authentication used today by PTL.InternalWeb.
    /// PTL.ExternalWeb does not call this - it registers cookie + CIDM OpenID Connect together via
    /// <c>AddCidmAuthentication</c> instead, since the two apps' identity providers are unrelated
    /// (Entra ID/SAML vs DEFRA Customer Identity) and a scheme can only be registered once per app.
    /// </summary>
    public static WebApplicationBuilder AddPtlDefaultCookieAuthentication(this WebApplicationBuilder builder)
    {
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.LoginPath = "/Account/Login";
                options.LogoutPath = "/Account/Logout";
            });

        return builder;
    }

    public static WebApplication UsePtlWebFrontEnd(this WebApplication app)
    {
        // Must run before anything reads Request.Scheme/Host (including UseExceptionHandler and the
        // OIDC handlers) - the ALB terminates TLS and talks plain HTTP to this ECS task, so without
        // this, Request.Scheme is always "http" and the OIDC redirect_uri sent to Entra/CIDM is built
        // wrong. KnownNetworks/KnownProxies are cleared because the ALB's ENI is never in the default
        // loopback-only trusted list, and it's the only thing that can reach this task (private
        // subnet, no public ingress), so trusting any upstream proxy here is safe.
        var forwardedHeadersOptions = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
        };
        forwardedHeadersOptions.KnownIPNetworks.Clear();
        forwardedHeadersOptions.KnownProxies.Clear();
        app.UseForwardedHeaders(forwardedHeadersOptions);

        // Configure the HTTP request pipeline.
        if (!app.Environment.IsDevelopment())
        {
            app.UseExceptionHandler("/Home/Error");

            // Sent only when the request is HTTPS - which, behind the ALB, the forwarded headers above establish.
            app.UseHsts();
        }

        // After the exception handler, so the error page it re-executes gets the headers too.
        app.Use(AddSecurityHeaders);

        // Correlation ID before request logging so the one-line-per-request log carries it, and so it's
        // available on HttpContext.Items for CorrelationIdDelegatingHandler when calling PTL.Api.
        app.UseCorrelationId();
        app.UseSerilogRequestLogging();

        // Serve static files from wwwroot
        app.UseStaticFiles();

        app.UseRouting();

        app.MapHealthEndpoints();

        app.UseAuthentication();
        app.UseAuthorization();

        app.MapStaticAssets();

        app.MapControllerRoute(
            name: "default",
            pattern: "{controller=Account}/{action=Login}/{id?}")
            .WithStaticAssets();

        // Ensure Razor Pages are available if any exist in the project
        app.MapRazorPages();

        return app;
    }

    private static Task AddSecurityHeaders(HttpContext context, RequestDelegate next)
    {
        var headers = context.Response.Headers;
        headers.ContentSecurityPolicy = ContentSecurityPolicy(CspNonce.Create(context));
        headers.XFrameOptions = "DENY";
        headers.XContentTypeOptions = "nosniff";
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        return next(context);
    }
}
