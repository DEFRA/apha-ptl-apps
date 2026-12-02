using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PTL.ApiClient;
using PTL.Contracts.Lookup;
using PTL.Contracts.Participant;
using PTL.Contracts.Scheme;
using PTL.InternalWeb.Features.ParticipantScheme;
using PTL.InternalWeb.Tests.Features.ParticipantScheme;
using PTL.InternalWeb.Tests.TestSupport;

namespace PTL.InternalWeb.Tests.Integration;

// Renders Features/ParticipantScheme/Views/Edit.cshtml and Create.cshtml (the shared
// _ParticipantSchemeFields partial) against legacy ParticipantScheme.aspx.
public class ParticipantSchemeFieldsRenderTests : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly Guid ParticipantSchemeId = Guid.Parse("ffffffff-0000-0000-0000-0000000000b1");
    private static readonly Guid ContractId = Guid.Parse("ffffffff-0000-0000-0000-0000000000b2");
    private static readonly Guid CustomerId = Guid.Parse("ffffffff-0000-0000-0000-0000000000b3");
    private static readonly Guid SchemeId = Guid.Parse("ffffffff-0000-0000-0000-0000000000b4");

    private readonly WebApplicationFactory<Program> _factory;
    private readonly WebApplicationFactory<Program> _overrideUserFactory;

    public ParticipantSchemeFieldsRenderTests(WebApplicationFactory<Program> factory)
    {
        var yearId = DateTime.UtcNow.Year;
        var participantSchemes = new FakeParticipantSchemeApiClient
        {
            ParticipantSchemeResponse = ParticipantSchemeControllerTests.SampleParticipantScheme(ParticipantSchemeId, ContractId) with
            {
                SchemeId = SchemeId,
                // February is already posted and not selected; January is the item's only month.
                CanEditFeb = false,
            },
            Context = new ParticipantSchemeContextResponse([true, false, true, true, true, true, true, true, true, true, true, true], [1]),
        };
        var contracts = new FakeContractApiClient
        {
            ContractResponse = ParticipantSchemeControllerTests.SampleContract(ContractId, CustomerId) with { YearId = yearId },
        };
        var schemes = new FakeSchemeApiClient
        {
            SchemeResponse = ParticipantSchemeControllerTests.SampleScheme(SchemeId, yearId, jan: true, feb: true),
            SearchResponse = new SchemeSearchResponse(
                [new SchemeSummaryResponse(Guid.NewGuid(), yearId, Guid.NewGuid(), "S1", "Salmonella", null, null, null, null, null, null)], 120, 1, 25),
        };

        void ConfigureFakes(IServiceCollection services)
        {
            services.RemoveAll<IParticipantSchemeApiClient>();
            services.AddSingleton<IParticipantSchemeApiClient>(participantSchemes);
            services.RemoveAll<IContractApiClient>();
            services.AddSingleton<IContractApiClient>(contracts);
            services.RemoveAll<IParticipantApiClient>();
            services.AddSingleton<IParticipantApiClient>(new FakeParticipantApiClient());
            services.RemoveAll<ISchemeApiClient>();
            services.AddSingleton<ISchemeApiClient>(schemes);
            services.RemoveAll<ILookupApiClient>();
            services.AddSingleton<ILookupApiClient>(new FakeLookupApiClient { WeightedPricingYears = [new YearResponse(yearId, $"{yearId}/{yearId + 1}")] });
        }

        _factory = factory.WithWebHostBuilder(builder => builder.ConfigureServices(ConfigureFakes));

        _overrideUserFactory = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                ConfigureFakes(services);
                services.Configure<TestAuthHandlerOptions>(
                    TestAuthHandler.SchemeName,
                    options => options.ResolvedRoles = "Contracts Admin,Override Schemes");
            }));
    }

    private async Task<string> PageAsync(string url, bool asOverrideUser = false)
    {
        var response = await (asOverrideUser ? _overrideUserFactory : _factory).CreateClient().GetAsync(url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    private async Task<string> MainContentAsync(string url, bool asOverrideUser = false) =>
        Regex.Match(await PageAsync(url, asOverrideUser), "<main.*?</main>", RegexOptions.Singleline).Value;

    private static string InputTag(string html, string id) => Regex.Match(html, $"<input[^>]*id=\"{id}\"[^>]*>").Value;

    // The Contracts and Contract Items crumbs are links here because the controller publishes the customer and contract ids; only their text is asserted.
    [Fact]
    public async Task Edit_RendersFullBreadcrumbTrail()
    {
        var crumbs = BreadcrumbHtml.Crumbs(await PageAsync($"/ParticipantScheme/Edit/{ParticipantSchemeId}"));

        Assert.Equal(["Home", "Manage Contracts", "Customers", "Contracts", "Contract Items", "Contract Item Details", "Edit Contract Item"], crumbs.Select(c => c.Text));
        Assert.Equal($"/ParticipantScheme/Details/{ParticipantSchemeId}", crumbs.Single(c => c.Text == "Contract Item Details").Href);
        Assert.Null(crumbs[^1].Href);
    }

    [Fact]
    public async Task Edit_SetsOfSamplesRequired_IsADropDownOfOneToTen()
    {
        var html = await MainContentAsync($"/ParticipantScheme/Edit/{ParticipantSchemeId}");

        var select = Regex.Match(html, "<select[^>]*id=\"NumberOfSetsRequired\".*?</select>", RegexOptions.Singleline).Value;
        Assert.NotEmpty(select);
        var values = Regex.Matches(select, "<option[^>]*value=\"(\\d+)\"").Select(m => int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)).ToList();
        Assert.Equal(Enumerable.Range(1, 10), values);
        Assert.Contains("Sets of Samples Required", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Edit_DoesNotShowAPrice_BecauseLegacyOnlyShowsItOnContractItems()
    {
        var html = await MainContentAsync($"/ParticipantScheme/Edit/{ParticipantSchemeId}");

        Assert.DoesNotContain("Price:", html, StringComparison.Ordinal);
        Assert.DoesNotContain("42.50", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Edit_MonthTable_UsesTheLegacyHeadingAndLocksPostedAndUnofferedMonths()
    {
        var html = await MainContentAsync($"/ParticipantScheme/Edit/{ParticipantSchemeId}");

        Assert.Contains("<h2 class=\"govuk-heading-m\">Months</h2>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("disabled", InputTag(html, "DistributionMonthJan"), StringComparison.Ordinal);
        Assert.Contains("disabled", InputTag(html, "DistributionMonthFeb"), StringComparison.Ordinal);
        Assert.Contains("disabled", InputTag(html, "DistributionMonthMar"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Edit_Months_AreListedInLegacyAprilToMarchOrder()
    {
        var html = await MainContentAsync($"/ParticipantScheme/Edit/{ParticipantSchemeId}");

        var names = Regex.Matches(html, "<td class=\"govuk-table__cell\">([A-Z][a-z]+)</td>").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(["April", "May", "June", "July", "August", "September", "October", "November", "December", "January", "February", "March"], names);
    }

    [Fact]
    public async Task Edit_OverrideButton_IsHiddenFromUsersWithoutTheOverrideSchemesRole()
    {
        var html = await MainContentAsync($"/ParticipantScheme/Edit/{ParticipantSchemeId}");

        Assert.DoesNotContain("ptl-override-button", html.Replace("document.getElementById('ptl-override-button')", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.DoesNotContain("OverrideModeActiveField", html.Replace("document.getElementById('OverrideModeActiveField')", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Edit_OverrideButton_IsShownToUsersInTheOverrideSchemesRole()
    {
        var html = await MainContentAsync($"/ParticipantScheme/Edit/{ParticipantSchemeId}", asOverrideUser: true);

        Assert.Matches("<button[^>]*id=\"ptl-override-button\"[^>]*>Override</button>", html);
        Assert.Matches("<input[^>]*id=\"OverrideModeActiveField\"", html);
    }

    [Fact]
    public async Task Edit_PricingPlan_CarriesTheSchemeCountsTheScriptNeedsAndOffersWeightedAndProRata()
    {
        var html = await MainContentAsync($"/ParticipantScheme/Edit/{ParticipantSchemeId}");

        var select = Regex.Match(html, "<select[^>]*id=\"PricingPlan\".*?</select>", RegexOptions.Singleline).Value;
        Assert.Contains("data-number-on-scheme=\"2\"", select, StringComparison.Ordinal);
        Assert.Contains("data-number-available=\"2\"", select, StringComparison.Ordinal);
        Assert.Contains("data-is-new=\"false\"", select, StringComparison.Ordinal);
        Assert.Contains("Weighted pricing plan", select, StringComparison.Ordinal);
        Assert.Contains("Pro rata", select, StringComparison.Ordinal);
        Assert.DoesNotContain("disabled", select[..select.IndexOf('>', StringComparison.Ordinal)], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Edit_InitialisedMonth_ShowsAnInlineWarningInsteadOfABrowserAlert()
    {
        var html = await MainContentAsync($"/ParticipantScheme/Edit/{ParticipantSchemeId}");

        Assert.Matches("(?s)govuk-warning-text.*?This Distribution has already been initialised \\(January\\)", html);
        Assert.DoesNotContain("alert(", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Edit_PackingInstructions_IsAMultiLineTextArea()
    {
        var html = await MainContentAsync($"/ParticipantScheme/Edit/{ParticipantSchemeId}");

        Assert.Matches("<textarea[^>]*id=\"PackingInstructions\"", html);
        Assert.Contains("Other Packaging Requirements", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_WithScheme_StartsWithEveryOpenMonthTickedAndFullSchemePricing()
    {
        var html = await MainContentAsync($"/ParticipantScheme/Create?contractId={ContractId}&customerId={CustomerId}&participantId={Guid.NewGuid()}&schemeId={SchemeId}");

        Assert.Contains("checked", InputTag(html, "DistributionMonthJan"), StringComparison.Ordinal);
        Assert.DoesNotContain("checked", InputTag(html, "DistributionMonthFeb"), StringComparison.Ordinal);
        Assert.Contains("disabled", InputTag(html, "DistributionMonthFeb"), StringComparison.Ordinal);
        var select = Regex.Match(html, "<select[^>]*id=\"PricingPlan\".*?</select>", RegexOptions.Singleline).Value;
        Assert.Contains("data-is-new=\"true\"", select, StringComparison.Ordinal);
        Assert.Contains("Full scheme pricing", select, StringComparison.Ordinal);
    }

    // The page controls submit page and pageSize; the Create action must bind them rather than ignore them. The scheme list has no search box (legacy has none).
    [Fact]
    public async Task Create_SchemeList_BindsThePagingValuesItsControlsSubmitAndHasNoSearchBox()
    {
        var html = await MainContentAsync($"/ParticipantScheme/Create?contractId={ContractId}&customerId={CustomerId}&page=2&pageSize=50");

        Assert.DoesNotContain("schemeSearchTerm", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Search schemes", html, StringComparison.Ordinal);
        Assert.Contains("<option value=\"50\" selected>50</option>", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Page 2\" aria-current=\"page\"", html, StringComparison.Ordinal);
    }

    // Choosing a participant applies it at once; the button only exists inside noscript so the page still works without scripting.
    [Fact]
    public async Task Create_ParticipantPicker_SubmitsOnChangeAndOnlyOffersAButtonWithoutScripting()
    {
        var page = await PageAsync($"/ParticipantScheme/Create?contractId={ContractId}&customerId={CustomerId}");

        var main = Regex.Match(page, "<main.*?</main>", RegexOptions.Singleline).Value;
        var form = Regex.Match(main, "<form[^>]*method=\"get\".*?</form>", RegexOptions.Singleline).Value;
        Assert.Contains("id=\"participantId\"", form, StringComparison.Ordinal);
        Assert.Matches("(?s)<noscript>.*?<button[^>]*type=\"submit\"[^>]*>Select Participant</button>.*?</noscript>", form);
        Assert.DoesNotContain("Select Participant", Regex.Replace(form, "(?s)<noscript>.*?</noscript>", string.Empty), StringComparison.Ordinal);
        Assert.Matches("(?s)getElementById\\('participantId'\\)\\.addEventListener\\('change'.*?this\\.form\\.submit\\(\\)", page);
        // Screen readers are told the page updates before they choose (WCAG 3.2.2).
        Assert.Contains("aria-describedby=\"participantId-hint\"", form, StringComparison.Ordinal);
        Assert.Contains("<span id=\"participantId-hint\" class=\"govuk-visually-hidden\">The page updates when you choose a participant</span>", form, StringComparison.Ordinal);
    }
}
