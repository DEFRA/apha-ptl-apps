using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PTL.ApiClient;
using PTL.Contracts.User;
using PTL.InternalWeb.Tests.TestSupport;

namespace PTL.InternalWeb.Tests.Integration;

// Renders Features/SystemAdministration/Views/ManageUserRoles.cshtml (legacy Admin/UserRoles.aspx) through the real MVC pipeline.
public class ManageUserRolesRenderTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly RoleResponse Admin = new(Guid.NewGuid(), "Admin");
    private static readonly RoleResponse Support = new(Guid.NewGuid(), "Support");

    private async Task<string> GetAsync()
    {
        var rows = new[] { new UserRoleRowResponse(Guid.NewGuid(), "dt2\\jsmith", "Jane Smith", [Support.RoleId]) };
        var client = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IUserApiClient>();
            services.AddSingleton<IUserApiClient>(new FakeUserApiClient { UserRoleGrid = rows });
            services.RemoveAll<IRoleApiClient>();
            services.AddSingleton<IRoleApiClient>(new FakeRoleApiClient { Roles = [Support, Admin] });
        })).CreateClient();

        return await client.GetStringAsync("/SystemAdministration/ManageUserRoles");
    }

    // One column per role makes the grid wider than the content column; it has to scroll inside the page
    // (like Preparation and Packaging) instead of widening the whole page.
    [Fact]
    public async Task Grid_ScrollsInsideALabelledRegionWithTheUserColumnPinned()
    {
        var html = await GetAsync();

        Assert.Matches("<section class=\"ptl-table-scroll ptl-table-scroll--sticky-first ptl-table-scroll--sticky-second\" aria-label=\"User roles\">\\s*<table", html);
        Assert.Contains("</table>\n    </section>", html.Replace("\r\n", "\n"), StringComparison.Ordinal);
    }

    private async Task<string> GetSignedInAsAsync(Guid signedInUserId)
    {
        var rows = new[]
        {
            new UserRoleRowResponse(signedInUserId, "dt2\\me", "Me Myself", [Admin.RoleId, Support.RoleId]),
            new UserRoleRowResponse(Guid.NewGuid(), "dt2\\other", "Other Person", [Admin.RoleId, Support.RoleId]),
        };
        var client = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.Configure<TestAuthHandlerOptions>(TestAuthHandler.SchemeName, options => options.UserId = signedInUserId);
            services.RemoveAll<IUserApiClient>();
            services.AddSingleton<IUserApiClient>(new FakeUserApiClient { UserRoleGrid = rows });
            services.RemoveAll<IRoleApiClient>();
            services.AddSingleton<IRoleApiClient>(new FakeRoleApiClient { Roles = [Support, Admin] });
        })).CreateClient();

        return await client.GetStringAsync("/SystemAdministration/ManageUserRoles");
    }

    private static string Box(string html, int row, RoleResponse role) =>
        Regex.Match(html, $"<input[^>]*id=\"Rows_{row}__{role.RoleId}\"[^>]*>").Value;

    // Legacy PreventAdminUncheck greyed out the Admin box on the signed-in user's own row only.
    [Fact]
    public async Task OwnAdminBox_IsDisabledExplainedAndStillPosted()
    {
        var html = await GetSignedInAsAsync(Guid.NewGuid());

        var own = Box(html, 0, Admin);
        Assert.Contains("disabled=\"disabled\"", own, StringComparison.Ordinal);
        Assert.Contains("checked=\"checked\"", own, StringComparison.Ordinal);
        Assert.Contains("aria-describedby=\"own-admin-hint\"", own, StringComparison.Ordinal);
        Assert.Contains("You cannot change your own Admin access", html, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(html, $"<input type=\"hidden\" name=\"Rows\\[0\\]\\.SelectedRoleIds\" value=\"{Admin.RoleId}\" />"));
    }

    [Fact]
    public async Task EverythingElse_StaysEditable()
    {
        var html = await GetSignedInAsAsync(Guid.NewGuid());

        Assert.DoesNotContain("disabled", Box(html, 0, Support), StringComparison.Ordinal);
        Assert.DoesNotContain("disabled", Box(html, 1, Admin), StringComparison.Ordinal);
        Assert.DoesNotContain("disabled", Box(html, 1, Support), StringComparison.Ordinal);
        Assert.Single(Regex.Matches(html, "<input type=\"hidden\" name=\"Rows\\[\\d\\]\\.SelectedRoleIds\""));
    }

    [Fact]
    public async Task WhenTheSignedInUserIsNotInTheGrid_NoBoxIsDisabledAndNoHintShows()
    {
        var html = await GetAsync();

        Assert.DoesNotContain("own-admin-hint", html, StringComparison.Ordinal);
        Assert.DoesNotContain("disabled=\"disabled\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Grid_ShowsUsernameThenNameThenOneColumnPerRole()
    {
        var html = await GetAsync();

        var headers = Regex.Matches(html, "<th scope=\"col\" class=\"govuk-table__header\">([^<]*)</th>").Select(m => m.Groups[1].Value);
        Assert.Equal(["Username", "Name", "Admin", "Support"], headers);
        Assert.Matches("<th scope=\"row\" class=\"govuk-table__header\">\\s*dt2\\\\jsmith", html);
        Assert.Contains("<td class=\"govuk-table__cell\">Jane Smith</td>", html, StringComparison.Ordinal);
        Assert.Contains("Support for Jane Smith", html, StringComparison.Ordinal);
    }

    // Only changed rows are posted, so their indices are sparse: Rows.index is what lets MVC bind past the gaps.
    [Fact]
    public async Task EveryRow_CarriesItsIndexAndMarkerButNoUnusedUsernameInput()
    {
        var html = await GetSignedInAsAsync(Guid.NewGuid());

        Assert.Equal(2, Regex.Count(html, "<tr class=\"govuk-table__row\" data-user-row>"));
        Assert.Contains("<input type=\"hidden\" name=\"Rows.index\" value=\"0\" />", html, StringComparison.Ordinal);
        Assert.Contains("<input type=\"hidden\" name=\"Rows.index\" value=\"1\" />", html, StringComparison.Ordinal);
        Assert.DoesNotContain("].Username", html, StringComparison.Ordinal);
        Assert.Contains("id=\"manage-user-roles-form\"", html, StringComparison.Ordinal);
        Assert.Contains("data-ptl-skipped", html, StringComparison.Ordinal);
    }

    private async Task<(HttpResponseMessage Response, FakeUserApiClient Api)> PostAsync(params KeyValuePair<string, string>[] fields)
    {
        var api = new FakeUserApiClient { UserRoleGrid = [new UserRoleRowResponse(Guid.NewGuid(), "dt2\\jsmith", "Jane Smith", [])] };
        var client = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IUserApiClient>();
            services.AddSingleton<IUserApiClient>(api);
            services.RemoveAll<IRoleApiClient>();
            services.AddSingleton<IRoleApiClient>(new FakeRoleApiClient { Roles = [Support, Admin] });
        })).CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var form = await client.GetAsync("/SystemAdministration/ManageUserRoles");
        var token = Regex.Match(await form.Content.ReadAsStringAsync(), "__RequestVerificationToken[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        var cookie = string.Join("; ", form.Headers.TryGetValues("Set-Cookie", out var cookies) ? cookies.Select(c => c.Split(';')[0]) : []);

        var body = new List<KeyValuePair<string, string>> { new("__RequestVerificationToken", token) };
        body.AddRange(fields);
        var request = new HttpRequestMessage(HttpMethod.Post, "/SystemAdministration/ManageUserRoles") { Content = new FormUrlEncodedContent(body) };
        request.Headers.Add("Cookie", cookie);
        return (await client.SendAsync(request), api);
    }

    [Fact]
    public async Task Post_WithSparseRowIndices_BindsEachPostedRowAndSavesNoOthers()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        var (response, api) = await PostAsync(
            new("Rows.index", "2"), new("Rows[2].UserId", first.ToString()), new("Rows[2].FriendlyName", "Jane Smith"),
            new("Rows[2].SelectedRoleIds", Admin.RoleId.ToString()), new("Rows[2].SelectedRoleIds", Support.RoleId.ToString()),
            new("Rows.index", "7"), new("Rows[7].UserId", second.ToString()), new("Rows[7].FriendlyName", "Bob Jones"));

        Assert.Equal(System.Net.HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(2, api.SetRolesCalls.Count);
        Assert.Equal(first, api.SetRolesCalls[0].UserId);
        Assert.Equal([Admin.RoleId, Support.RoleId], api.SetRolesCalls[0].Request.RoleIds);
        Assert.Equal(second, api.SetRolesCalls[1].UserId);
        Assert.Empty(api.SetRolesCalls[1].Request.RoleIds);
    }

    [Fact]
    public async Task Post_WithNoRows_MakesNoApiCall()
    {
        var (response, api) = await PostAsync();

        Assert.Equal(System.Net.HttpStatusCode.Redirect, response.StatusCode);
        Assert.Empty(api.SetRolesCalls);
    }
}
