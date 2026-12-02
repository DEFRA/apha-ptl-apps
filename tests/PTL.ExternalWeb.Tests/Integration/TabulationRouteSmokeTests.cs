using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PTL.ApiClient.Distribution;
using PTL.Contracts.Distribution;
using PTL.ExternalWeb.Infrastructure.Pdf;
using PTL.ExternalWeb.Tests.TestSupport;

namespace PTL.ExternalWeb.Tests.Integration;

// Full-pipeline smoke tests for story 744651 (View Reports): the published tabulations list
// (legacy Tabulations.aspx), the read-only report (TabulationView.aspx) and the data-table
// Assessment Results screen (AssessmentResults.aspx).
public class TabulationRouteSmokeTests : IClassFixture<PtlExternalWebTestFactory>
{
    private readonly PtlExternalWebTestFactory _factory;

    public TabulationRouteSmokeTests(PtlExternalWebTestFactory factory) => _factory = factory;

    private static PublishedTabulationSummaryResponse Summary(
        Guid tabulationId, string reference, string schemeCode, string schemeName, string tabulationName,
        DateTime date, int yearId, int monthId) =>
        new(tabulationId, reference, schemeCode, schemeName, tabulationName, date, yearId, monthId);

    private static TabulationReportResponse Report(
        Guid tabulationId, Guid? assessmentTestId = null, bool showUkasLogo = false, TabulationSignatoryResponse? signatory = null,
        string standardTabulationTextHtml = "") => new(
        tabulationId,
        IsPublished: true,
        DistributionTabulationId: tabulationId,
        Title: "FINAL REPORT for D1a/S1 BT: Brucella",
        TabulationName: "Summary",
        DistributionDateText: "Date Of Distribution: 01/05/2026",
        StandardTabulationTextHtml: standardTabulationTextHtml,
        CommentsHtml: "",
        TestConsultantCommentsHtml: "",
        TestConsultantCommentsTitle: "Comments :",
        ShowUkasLogo: showUkasLogo,
        Signatory: signatory,
        ParticipantOptions: [],
        SelectedParticipantId: Guid.Empty,
        ViewerOptions: [],
        SelectedViewerId: Guid.Empty,
        Tables:
        [
            new TabulationTableResponse(
                "Culture",
                [new TabulationGridRowResponse([new TabulationCellResponse("S001", 1, 1, "Cell", false)], IsHeader: false)],
                assessmentTestId)
        ],
        Ratings: null,
        Attachment: null,
        Print: new TabulationPrintResponse([], [], []),
        DistributionHeading: "D1a/S1 BT: Brucella");

    private HttpClient CreateClient(FakeDistributionApiClient apiClient, IHtmlToPdfRenderer? pdfRenderer = null) =>
        _factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IDistributionApiClient>();
                services.AddSingleton<IDistributionApiClient>(apiClient);

                if (pdfRenderer is not null)
                {
                    services.RemoveAll<IHtmlToPdfRenderer>();
                    services.AddSingleton(pdfRenderer);
                }
            })).CreateClient();

    private static async Task<Dictionary<string, string>> SignInAsync(
        HttpClient client, string roles, Guid? participantId = null, Guid? viewerId = null, Guid? contactId = null)
    {
        var cookies = new Dictionary<string, string>();
        var query = $"roles={Uri.EscapeDataString(roles)}";
        if (participantId is not null)
        {
            query += $"&participantId={participantId}";
        }

        if (viewerId is not null)
        {
            query += $"&viewerId={viewerId}";
        }

        if (contactId is not null)
        {
            query += $"&contactId={contactId}";
        }

        var signInResponse = await client.GetAsync($"{PtlExternalWebTestFactory.TestSignInPath}?{query}");
        CookieForwardingHttpClient.CaptureCookies(signInResponse, cookies);
        return cookies;
    }

    [Fact]
    public async Task Index_ParticipantWithTabulations_RendersGridWithViewLinks()
    {
        var tabulationId = Guid.NewGuid();
        var apiClient = new FakeDistributionApiClient
        {
            Tabulations = new PublishedTabulationSummaryListResponse(
                [Summary(tabulationId, "D1a/00001", "BT", "Brucella", "Summary", new DateTime(2026, 5, 1), 2026, 5)])
        };
        var client = CreateClient(apiClient);
        var cookies = await SignInAsync(client, "Participant,Viewer", participantId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(client, HttpMethod.Get, "/Tabulation/Index", cookies);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("D1a/00001", body);
        Assert.Contains("BT", body);
        Assert.Contains("Brucella", body);
        Assert.Contains($"/Tabulation/Report?publishedTabulationId={tabulationId}", body);
    }

    [Fact]
    public async Task Index_SortedAcrossYears_ByDistributionDate_OrdersByTheChosenColumn()
    {
        var apiClient = new FakeDistributionApiClient
        {
            Tabulations = new PublishedTabulationSummaryListResponse(
            [
                Summary(Guid.NewGuid(), "D1a/00001", "BT", "Brucella", "Zebra report", new DateTime(2026, 5, 1), 2026, 5),
                Summary(Guid.NewGuid(), "D1a/00002", "BT", "Brucella", "Apple report", new DateTime(2025, 5, 1), 2025, 5),
            ])
        };
        var client = CreateClient(apiClient);
        var cookies = await SignInAsync(client, "Participant,Viewer", participantId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(
            client, HttpMethod.Get, "/Tabulation/Index?sortBy=distributionDate&sortDir=asc", cookies);
        var body = await response.Content.ReadAsStringAsync();

        Assert.True(body.IndexOf("D1a/00002", StringComparison.Ordinal) < body.IndexOf("D1a/00001", StringComparison.Ordinal),
            "Expected the earlier distribution date row to appear first when sorting ascending by distributionDate.");
    }

    [Fact]
    public async Task Index_NoTabulations_RendersEmptyStateMessage()
    {
        var client = CreateClient(new FakeDistributionApiClient());
        var cookies = await SignInAsync(client, "Viewer", viewerId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(client, HttpMethod.Get, "/Tabulation/Index", cookies);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("There are no reports to display.", body);
    }

    [Fact]
    public async Task Index_SortedByColumn_RendersVisibleSortIndicatorNotJustAriaSort()
    {
        var apiClient = new FakeDistributionApiClient
        {
            Tabulations = new PublishedTabulationSummaryListResponse(
                [Summary(Guid.NewGuid(), "D1a/00001", "BT", "Brucella", "Summary", new DateTime(2026, 5, 1), 2026, 5)])
        };
        var client = CreateClient(apiClient);
        var cookies = await SignInAsync(client, "Participant,Viewer", participantId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(
            client, HttpMethod.Get, "/Tabulation/Index?sortBy=schemeCode&sortDir=asc", cookies);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("""Scheme code<span aria-hidden="true"> ▲</span><span class="govuk-visually-hidden">, sorted ascending, select to sort descending</span>""", body, StringComparison.Ordinal);
        Assert.Contains("""Scheme name<span class="govuk-visually-hidden">, select to sort ascending</span>""", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Index_RendersYearAsADropdownOfAvailableYearsNotFreeText()
    {
        var apiClient = new FakeDistributionApiClient
        {
            Tabulations = new PublishedTabulationSummaryListResponse(
                [Summary(Guid.NewGuid(), "D1a/00001", "BT", "Brucella", "Summary", new DateTime(2026, 5, 1), 2026, 5)])
        };
        var client = CreateClient(apiClient);
        var cookies = await SignInAsync(client, "Participant,Viewer", participantId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(client, HttpMethod.Get, "/Tabulation/Index?year=2026", cookies);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("""<select class="govuk-select" id="year" name="year">""", body, StringComparison.Ordinal);
        Assert.Contains("""<option value="2026" selected="selected">2026</option>""", body, StringComparison.Ordinal);
        Assert.DoesNotContain("type=\"number\" id=\"year\"", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Report_ApiResolvesTheTabulation_RendersTheTable()
    {
        var tabulationId = Guid.NewGuid();
        var apiClient = new FakeDistributionApiClient { PublishedTabulation = Report(tabulationId) };
        var client = CreateClient(apiClient);
        var cookies = await SignInAsync(client, "Participant,Viewer", participantId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(
            client, HttpMethod.Get, $"/Tabulation/Report?publishedTabulationId={tabulationId}", cookies);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("S001", body);
        Assert.Contains("Generate PDF", body);
        Assert.Contains("target=\"_blank\"", body, StringComparison.Ordinal);
        Assert.Contains("rel=\"noopener noreferrer\"", body, StringComparison.Ordinal);

        // No participant/viewer switcher form - the ExternalWeb report is always the signed-in
        // user's own, unlike InternalWeb's staff-facing equivalent.
        var main = Regex.Match(body, "<main.*?</main>", RegexOptions.Singleline).Value;
        Assert.DoesNotContain("<select", main, StringComparison.Ordinal);
    }

    private static TabulationReportResponse ReportWithPrint(Guid tabulationId, TabulationSignatoryResponse? signatory = null) =>
        Report(tabulationId, assessmentTestId: Guid.NewGuid(), signatory: signatory) with
        {
            Ratings = new TabulationTableResponse(
                "QAU Ratings",
                [new TabulationGridRowResponse([new TabulationCellResponse("Lab Code", 1, 1, "Header1", false)], IsHeader: true)],
                null),
            Print = new TabulationPrintResponse(
                [new TabulationPrintParticipantResponse("2567", true, string.Empty)],
                [
                    new TabulationPrintTestResponse(
                        "Culture",
                        [],
                        [
                            new TabulationPrintSampleColumnResponse(
                                "26/1028",
                                "Sample description",
                                [new TabulationPrintResultColumnResponse("Pathogen", "Salmonella", [new TabulationPrintResultResponse("Salmonella", 1)])]),
                        ]),
                ],
                []),
        };

    private async Task<string> GetReportBodyAsync(TabulationReportResponse report)
    {
        var client = CreateClient(new FakeDistributionApiClient { PublishedTabulation = report });
        var cookies = await SignInAsync(client, "Participant,Viewer", participantId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(
            client, HttpMethod.Get, $"/Tabulation/Report?publishedTabulationId={report.TabulationId}", cookies);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return Regex.Match(await response.Content.ReadAsStringAsync(), "<main.*?</main>", RegexOptions.Singleline).Value;
    }

    [Fact]
    public async Task Report_WithPrintData_RendersEachSampleAndTheRatingsAsExpandedAccordionSections()
    {
        var main = await GetReportBodyAsync(ReportWithPrint(Guid.NewGuid()));

        Assert.Contains("""<div class="govuk-accordion" data-module="govuk-accordion" id="tabulation-test-1">""", main, StringComparison.Ordinal);
        Assert.Contains("""<div class="govuk-accordion__section govuk-accordion__section--expanded">""", main, StringComparison.Ordinal);
        Assert.Contains("""<span class="govuk-accordion__section-button" id="tabulation-test-1-heading-1">26/1028</span>""", main, StringComparison.Ordinal);
        Assert.Contains("""id="tabulation-test-1-content-1" class="govuk-accordion__section-content">""", main, StringComparison.Ordinal);
        Assert.Contains("""<span class="govuk-accordion__section-button" id="tabulation-ratings-heading-1">QAU Ratings</span>""", main, StringComparison.Ordinal);
        Assert.Contains("Sample 26/1028 results for Culture", main, StringComparison.Ordinal);
        Assert.Contains("View assessment results", main, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Report_WithoutPrintData_KeepsTheOneTablePerTestLayout()
    {
        var main = await GetReportBodyAsync(Report(Guid.NewGuid()));

        Assert.DoesNotContain("govuk-accordion", main, StringComparison.Ordinal);
        Assert.Contains("S001", main, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Report_WithASignatory_ShowsTheSigningUsersNameInTheSignature()
    {
        var signatory = new TabulationSignatoryResponse("Version: 14/04/2026", "Silambarasan Duraiswamy", ["Animal and Plant Health Agency"], "Issued: 06/11/2026");

        var main = await GetReportBodyAsync(Report(Guid.NewGuid(), signatory: signatory));

        Assert.Matches("""<div class="cellTabulationSignature">\s*<h3 class="govuk-heading-m govuk-!-margin-bottom-1">Silambarasan Duraiswamy</h3>""", main);
        Assert.Contains("Issued: 06/11/2026", main, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Report_WithABlankSignatoryName_OmitsTheEmptyNameLine()
    {
        var signatory = new TabulationSignatoryResponse("Version: 14/04/2026", "  ", ["Animal and Plant Health Agency"], "Issued: 06/11/2026");

        var main = await GetReportBodyAsync(Report(Guid.NewGuid(), signatory: signatory));

        Assert.DoesNotMatch("""<div class="cellTabulationSignature">\s*<h3[^>]*>\s*</h3>""", main);
        Assert.Contains("Animal and Plant Health Agency", main, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Report_WithConsultantComments_ShowsTheCommentsUnderAnH3Heading()
    {
        var report = Report(Guid.NewGuid()) with
        {
            TestConsultantCommentsHtml = "<p>Adding dev testing comments</p>",
            TestConsultantCommentsTitle = "Comments :",
        };

        var main = await GetReportBodyAsync(report);

        Assert.Contains("""<h3 class="govuk-heading-m">Comments :</h3>""", main, StringComparison.Ordinal);
        Assert.Contains("Adding dev testing comments", main, StringComparison.Ordinal);
    }

    private const string ListUrlWithFilters = "/Tabulation/Index?year=2026&month=5&sortBy=schemeCode&sortDir=desc";

    [Fact]
    public async Task Index_ViewLink_CarriesTheCurrentListUrlAsReturnUrl()
    {
        var tabulationId = Guid.NewGuid();
        var apiClient = new FakeDistributionApiClient
        {
            Tabulations = new PublishedTabulationSummaryListResponse(
                [Summary(tabulationId, "D1a/00001", "BT", "Brucella", "Summary", new DateTime(2026, 5, 1), 2026, 5)])
        };
        var client = CreateClient(apiClient);
        var cookies = await SignInAsync(client, "Participant,Viewer", participantId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(client, HttpMethod.Get, ListUrlWithFilters, cookies);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Contains(
            $"returnUrl={Uri.EscapeDataString(ListUrlWithFilters)}",
            body.Replace("&amp;", "&", StringComparison.Ordinal),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Report_WithReturnUrl_BackAndAssessmentLinksKeepTheListFilters()
    {
        var tabulationId = Guid.NewGuid();
        var apiClient = new FakeDistributionApiClient { PublishedTabulation = Report(tabulationId, assessmentTestId: Guid.NewGuid()) };
        var client = CreateClient(apiClient);
        var cookies = await SignInAsync(client, "Participant,Viewer", participantId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(
            client, HttpMethod.Get, $"/Tabulation/Report?publishedTabulationId={tabulationId}&returnUrl={Uri.EscapeDataString(ListUrlWithFilters)}", cookies);
        var main = Regex.Match(await response.Content.ReadAsStringAsync(), "<main.*?</main>", RegexOptions.Singleline).Value.Replace("&amp;", "&", StringComparison.Ordinal);

        Assert.Contains($"href=\"{ListUrlWithFilters}\">Back</a>", main, StringComparison.Ordinal);
        Assert.Contains($"returnUrl={Uri.EscapeDataString(ListUrlWithFilters)}", main, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AssessmentResults_WithReturnUrl_BackReturnsToTheReportKeepingTheListFilters()
    {
        var tabulationId = Guid.NewGuid();
        var apiClient = new FakeDistributionApiClient
        {
            AssessmentResults = new AssessmentResultsResponse(
                IsAssessmentSubmitted: true,
                Titles: [],
                XAxisTitle: "Score",
                YAxisTitle: "Number of participants",
                Scores: [new AssessmentScoreFrequencyResponse(2, "Satisfactory", 5)],
                DistributionHeading: "D1a/S1 BT: Brucella")
        };
        var client = CreateClient(apiClient);
        var cookies = await SignInAsync(client, "Participant,Viewer", participantId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(
            client,
            HttpMethod.Get,
            $"/Tabulation/AssessmentResults?publishedTabulationId={tabulationId}&testId={Guid.NewGuid()}&returnUrl={Uri.EscapeDataString(ListUrlWithFilters)}",
            cookies);
        var main = Regex.Match(await response.Content.ReadAsStringAsync(), "<main.*?</main>", RegexOptions.Singleline).Value.Replace("&amp;", "&", StringComparison.Ordinal);

        Assert.Contains($"/Tabulation/Report?publishedTabulationId={tabulationId}&returnUrl={Uri.EscapeDataString(ListUrlWithFilters)}\">Back</a>", main, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://evil.example/Tabulation/Index")]
    [InlineData("//evil.example/Tabulation/Index")]
    [InlineData("/\\evil.example")]
    [InlineData("javascript:alert(1)")]
    [InlineData("/Home/Index")]
    [InlineData("/Tabulation/Index/../../Account/Logout")]
    public async Task Report_WithUnsafeReturnUrl_IgnoresItAndBacksToTheList(string returnUrl)
    {
        var tabulationId = Guid.NewGuid();
        var apiClient = new FakeDistributionApiClient { PublishedTabulation = Report(tabulationId) };
        var client = CreateClient(apiClient);
        var cookies = await SignInAsync(client, "Participant,Viewer", participantId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(
            client, HttpMethod.Get, $"/Tabulation/Report?publishedTabulationId={tabulationId}&returnUrl={Uri.EscapeDataString(returnUrl)}", cookies);
        var main = Regex.Match(await response.Content.ReadAsStringAsync(), "<main.*?</main>", RegexOptions.Singleline).Value;

        Assert.Matches("<a class=\"govuk-button govuk-button--secondary\" href=\"/Tabulation(/Index)?\">Back</a>", main);
        Assert.DoesNotContain("evil.example", main, StringComparison.Ordinal);
        Assert.DoesNotContain("javascript:", main, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Report_WithReturnUrl_BreadcrumbReportsLinksToTheFilteredList()
    {
        var tabulationId = Guid.NewGuid();
        var apiClient = new FakeDistributionApiClient { PublishedTabulation = Report(tabulationId) };
        var client = CreateClient(apiClient);
        var cookies = await SignInAsync(client, "Participant,Viewer", participantId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(
            client, HttpMethod.Get, $"/Tabulation/Report?publishedTabulationId={tabulationId}&returnUrl={Uri.EscapeDataString(ListUrlWithFilters)}", cookies);
        var breadcrumbs = Regex.Match(await response.Content.ReadAsStringAsync(), "<nav class=\"govuk-breadcrumbs\".*?</nav>", RegexOptions.Singleline).Value
            .Replace("&amp;", "&", StringComparison.Ordinal);

        Assert.Contains($"<a class=\"govuk-breadcrumbs__link\" href=\"{ListUrlWithFilters}\">Reports</a>", breadcrumbs, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AssessmentResults_WithReturnUrl_BreadcrumbsKeepTheListFiltersThroughTheReport()
    {
        var tabulationId = Guid.NewGuid();
        var apiClient = new FakeDistributionApiClient
        {
            AssessmentResults = new AssessmentResultsResponse(
                IsAssessmentSubmitted: true,
                Titles: [],
                XAxisTitle: "Score",
                YAxisTitle: "Number of participants",
                Scores: [new AssessmentScoreFrequencyResponse(2, "Satisfactory", 5)],
                DistributionHeading: "D1a/S1 BT: Brucella")
        };
        var client = CreateClient(apiClient);
        var cookies = await SignInAsync(client, "Participant,Viewer", participantId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(
            client,
            HttpMethod.Get,
            $"/Tabulation/AssessmentResults?publishedTabulationId={tabulationId}&testId={Guid.NewGuid()}&returnUrl={Uri.EscapeDataString(ListUrlWithFilters)}",
            cookies);
        var breadcrumbs = Regex.Match(await response.Content.ReadAsStringAsync(), "<nav class=\"govuk-breadcrumbs\".*?</nav>", RegexOptions.Singleline).Value
            .Replace("&amp;", "&", StringComparison.Ordinal);

        Assert.Contains($"<a class=\"govuk-breadcrumbs__link\" href=\"{ListUrlWithFilters}\">Reports</a>", breadcrumbs, StringComparison.Ordinal);
        Assert.Contains($"href=\"/Tabulation/Report?publishedTabulationId={tabulationId}&returnUrl={Uri.EscapeDataString(ListUrlWithFilters)}\">View reports</a>", breadcrumbs, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Report_Breadcrumb_ShowsReportsLinkThenViewReportsAsPlainCurrentPage()
    {
        var tabulationId = Guid.NewGuid();
        var apiClient = new FakeDistributionApiClient { PublishedTabulation = Report(tabulationId) };
        var client = CreateClient(apiClient);
        var cookies = await SignInAsync(client, "Participant,Viewer", participantId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(
            client, HttpMethod.Get, $"/Tabulation/Report?publishedTabulationId={tabulationId}", cookies);
        var body = await response.Content.ReadAsStringAsync();

        var breadcrumbs = Regex.Match(body, "<nav class=\"govuk-breadcrumbs\".*?</nav>", RegexOptions.Singleline).Value;
        Assert.Matches("<a class=\"govuk-breadcrumbs__link\" href=\"/Tabulation(/Index)?\">Reports</a>", breadcrumbs);
        Assert.Contains("<li class=\"govuk-breadcrumbs__list-item\" aria-current=\"page\">View reports</li>", breadcrumbs, StringComparison.Ordinal);
        Assert.DoesNotContain(">Results</", breadcrumbs, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AssessmentResults_Breadcrumb_LinksBackThroughReportsAndTheReportWithItsId()
    {
        var tabulationId = Guid.NewGuid();
        var apiClient = new FakeDistributionApiClient
        {
            AssessmentResults = new AssessmentResultsResponse(
                IsAssessmentSubmitted: true,
                Titles: ["Assessment results for Culture test"],
                XAxisTitle: "Score",
                YAxisTitle: "Number of participants",
                Scores: [new AssessmentScoreFrequencyResponse(2, "Satisfactory", 5)],
                DistributionHeading: "D1a/S1 BT: Brucella")
        };
        var client = CreateClient(apiClient);
        var cookies = await SignInAsync(client, "Participant,Viewer", participantId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(
            client, HttpMethod.Get, $"/Tabulation/AssessmentResults?publishedTabulationId={tabulationId}&testId={Guid.NewGuid()}", cookies);
        var body = await response.Content.ReadAsStringAsync();

        var breadcrumbs = Regex.Match(body, "<nav class=\"govuk-breadcrumbs\".*?</nav>", RegexOptions.Singleline).Value;
        Assert.Matches("<a class=\"govuk-breadcrumbs__link\" href=\"/Tabulation(/Index)?\">Reports</a>", breadcrumbs);
        Assert.Contains($"href=\"/Tabulation/Report?publishedTabulationId={tabulationId}\">View reports</a>", breadcrumbs, StringComparison.Ordinal);
        Assert.Contains("<li class=\"govuk-breadcrumbs__list-item\" aria-current=\"page\">Assessment results</li>", breadcrumbs, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GeneratePdf_WhenReportExists_ReturnsPdfFile()
    {
        var tabulationId = Guid.NewGuid();
        var expectedPdf = "%PDF-1.7"u8.ToArray();
        var apiClient = new FakeDistributionApiClient { PublishedTabulation = Report(tabulationId) };
        var client = CreateClient(apiClient, new FakeHtmlToPdfRenderer(expectedPdf));
        var cookies = await SignInAsync(client, "Participant,Viewer", participantId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(
            client, HttpMethod.Get, $"/Tabulation/GeneratePdf?publishedTabulationId={tabulationId}", cookies);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("inline", response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Contains("filename=\"D1a_S1_BT_ Brucella_01_05_2026.pdf\"", response.Content.Headers.ContentDisposition?.ToString(), StringComparison.Ordinal);
        Assert.Equal(expectedPdf, await response.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Report_WithSignatoryAndUkasLogo_RendersVersionAboveTheLogo()
    {
        // Legacy TabulationView.aspx's tabulation-footer stacks tabulation-version-info ->
        // tabulation-certification-logo -> tabulation-signature-address in that order (not the
        // version paired beside the address in a two-column row).
        var tabulationId = Guid.NewGuid();
        var signatory = new TabulationSignatoryResponse("Version 3, dated 01/05/2026", "Dr Jane Smith", ["Addr line 1"], "Issued 01/05/2026");
        var apiClient = new FakeDistributionApiClient { PublishedTabulation = Report(tabulationId, showUkasLogo: true, signatory: signatory) };
        var client = CreateClient(apiClient);
        var cookies = await SignInAsync(client, "Participant,Viewer", participantId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(
            client, HttpMethod.Get, $"/Tabulation/Report?publishedTabulationId={tabulationId}", cookies);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var versionIndex = body.IndexOf("Version 3, dated 01/05/2026", StringComparison.Ordinal);
        var logoIndex = body.IndexOf("ukas.png", StringComparison.Ordinal);
        Assert.True(versionIndex >= 0 && logoIndex >= 0 && versionIndex < logoIndex,
            "Expected the Version text to appear before the UKAS logo image in the rendered page.");
        Assert.Contains("<div class=\"cellTabulationSignature2 cellTabulationIssued\">Issued 01/05/2026</div>", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Report_Heading_IsTheLegacyFinalReportTitle()
    {
        var tabulationId = Guid.NewGuid();
        var apiClient = new FakeDistributionApiClient { PublishedTabulation = Report(tabulationId) };
        var client = CreateClient(apiClient);
        var cookies = await SignInAsync(client, "Participant,Viewer", participantId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(
            client, HttpMethod.Get, $"/Tabulation/Report?publishedTabulationId={tabulationId}", cookies);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Contains("<h2 class=\"govuk-heading-m\">FINAL REPORT for D1a/S1 BT: Brucella</h2>", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Report_WithStandardTabulationText_RendersAsPlainGovUkBodyNotABoxedComment()
    {
        // ExternalWeb's own legacy TabulationView.aspx never boxes Standard Tabulation Text,
        // Sample Comments or Test Consultant Comments (unlike InternalWeb's staff-facing
        // Tabulation.aspx, whose divTestConsultantComments class renders a bordered card) - this
        // app's markup must not carry that InternalWeb-only styling over.
        var tabulationId = Guid.NewGuid();
        var apiClient = new FakeDistributionApiClient
        {
            PublishedTabulation = Report(tabulationId, standardTabulationTextHtml: "<p>Store samples at -20C.</p>")
        };
        var client = CreateClient(apiClient);
        var cookies = await SignInAsync(client, "Participant,Viewer", participantId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(
            client, HttpMethod.Get, $"/Tabulation/Report?publishedTabulationId={tabulationId}", cookies);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("""<div class="govuk-body">""", body, StringComparison.Ordinal);
        Assert.Contains("Store samples at -20C.", body, StringComparison.Ordinal);
        Assert.DoesNotContain("divTestConsultantComments", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Report_ApiResolvesNothingForThisUser_RendersNotFound()
    {
        // Covers the Access Restrictions AC: ParticipantTabulationService only ever serves a
        // publishedTabulationId that is present in spgTabulations' own result for this contact id, so a
        // tampered id that belongs to someone else's scheme also resolves to nothing.
        var apiClient = new FakeDistributionApiClient { PublishedTabulation = null };
        var client = CreateClient(apiClient);
        var cookies = await SignInAsync(client, "Participant,Viewer", participantId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(
            client, HttpMethod.Get, $"/Tabulation/Report?publishedTabulationId={Guid.NewGuid()}", cookies);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Index_SendsTheSignedInContactIdLabAndViewer_IgnoringQueryStringIds()
    {
        var contactId = Guid.NewGuid();
        var labId = Guid.NewGuid();
        var viewerId = Guid.NewGuid();
        var apiClient = new FakeDistributionApiClient { Tabulations = new PublishedTabulationSummaryListResponse([]) };
        var client = CreateClient(apiClient);
        var cookies = await SignInAsync(client, "Participant,Viewer", participantId: labId, viewerId: viewerId, contactId: contactId);

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(
            client, HttpMethod.Get, $"/Tabulation/Index?ssoIdExt={Guid.NewGuid()}&participantId={Guid.NewGuid()}", cookies);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new ExternalTabulationCaller(contactId, labId, viewerId), Assert.Single(apiClient.TabulationCallers));
    }

    [Fact]
    public async Task Report_TestConsultant_SendsOnlyTheContactId()
    {
        var contactId = Guid.NewGuid();
        var tabulationId = Guid.NewGuid();
        var apiClient = new FakeDistributionApiClient { PublishedTabulation = Report(tabulationId) };
        var client = CreateClient(apiClient);
        var cookies = await SignInAsync(client, "Test Consultant,Viewer", contactId: contactId);

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(
            client, HttpMethod.Get, $"/Tabulation/Report?publishedTabulationId={tabulationId}", cookies);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new ExternalTabulationCaller(contactId, null, null), Assert.Single(apiClient.TabulationCallers));
    }

    [Fact]
    public async Task AssessmentResults_SubmittedScores_RendersDetailsChartAndDataTable()
    {
        var tabulationId = Guid.NewGuid();
        var testId = Guid.NewGuid();
        var apiClient = new FakeDistributionApiClient
        {
            AssessmentResults = new AssessmentResultsResponse(
                IsAssessmentSubmitted: true,
                Titles:
                [
                    "Bar chart shows the frequency of assessment scores",
                    "Scheme: Brucella: serology",
                    "Tabulation: Summary A",
                    "Average score: 3.5",
                ],
                XAxisTitle: "Assessment Score",
                YAxisTitle: "Frequency",
                Scores: [new AssessmentScoreFrequencyResponse(2, "Satisfactory", 5)],
                DistributionHeading: "D1a/S1 BT: Brucella")
        };
        var client = CreateClient(apiClient);
        var cookies = await SignInAsync(client, "Participant,Viewer", participantId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(
            client, HttpMethod.Get, $"/Tabulation/AssessmentResults?publishedTabulationId={tabulationId}&testId={testId}", cookies);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<dt class=\"govuk-summary-list__key\">Scheme</dt>", body, StringComparison.Ordinal);
        Assert.Contains("<dd class=\"govuk-summary-list__value\">Brucella: serology</dd>", body, StringComparison.Ordinal);
        Assert.Contains("<dt class=\"govuk-summary-list__key\">Report</dt>", body, StringComparison.Ordinal);
        Assert.DoesNotContain(">Tabulation</dt>", body, StringComparison.Ordinal);
        Assert.Contains("Score distribution chart", body, StringComparison.Ordinal);
        Assert.Contains("<svg class=\"ptl-assessment-chart\"", body, StringComparison.Ordinal);
        Assert.Contains("fill=\"#00703c\"", body, StringComparison.Ordinal);
        Assert.Contains("Assessment results data table", body, StringComparison.Ordinal);
        Assert.Contains("Frequency of assessment scores</caption>", body, StringComparison.Ordinal);
        Assert.Contains("<th scope=\"row\" class=\"govuk-table__header\">Satisfactory</th>", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AssessmentResults_NotSubmitted_ShowsTheMessageWithoutAChart()
    {
        var apiClient = new FakeDistributionApiClient
        {
            AssessmentResults = new AssessmentResultsResponse(
                IsAssessmentSubmitted: false,
                Titles: [],
                XAxisTitle: "Assessment Score",
                YAxisTitle: "Frequency",
                Scores: [],
                DistributionHeading: "D1a/S1 BT: Brucella")
        };
        var client = CreateClient(apiClient);
        var cookies = await SignInAsync(client, "Participant,Viewer", participantId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(
            client, HttpMethod.Get, $"/Tabulation/AssessmentResults?publishedTabulationId={Guid.NewGuid()}&testId={Guid.NewGuid()}", cookies);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Assessment results have not yet been submitted for this test.", body, StringComparison.Ordinal);
        Assert.DoesNotContain("ptl-assessment-chart", body, StringComparison.Ordinal);
        Assert.DoesNotContain("govuk-summary-list", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AssessmentResults_ApiResolvesNothingForThisUser_RendersNotFound()
    {
        var apiClient = new FakeDistributionApiClient { AssessmentResults = null };
        var client = CreateClient(apiClient);
        var cookies = await SignInAsync(client, "Participant,Viewer", participantId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(
            client, HttpMethod.Get, $"/Tabulation/AssessmentResults?publishedTabulationId={Guid.NewGuid()}&testId={Guid.NewGuid()}", cookies);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("reference", "D1a/00001", "D1a/00002")]
    [InlineData("schemeName", "Brucella", "Tuberculosis")]
    public async Task Index_SortedByEachColumn_OrdersTabulationsByThatColumn(string sortBy, string firstValue, string secondValue)
    {
        // "TB" alone could match a random antiforgery token earlier in the page, so the name is a longer, unmistakable word.
        var apiClient = new FakeDistributionApiClient
        {
            Tabulations = new PublishedTabulationSummaryListResponse(
            [
                Summary(Guid.NewGuid(), "D1a/00002", "TB", "Tuberculosis", "Summary B", new DateTime(2026, 5, 1), 2026, 5),
                Summary(Guid.NewGuid(), "D1a/00001", "BT", "Brucella", "Summary A", new DateTime(2026, 4, 1), 2026, 4),
            ])
        };
        var client = CreateClient(apiClient);
        var cookies = await SignInAsync(client, "Participant,Viewer", participantId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(
            client, HttpMethod.Get, $"/Tabulation/Index?sortBy={sortBy}&sortDir=asc", cookies);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var rowMatches = Regex.Matches(body, "<tr class=\"govuk-table__row\">(?<row>.*?)</tr>", RegexOptions.Singleline);
        var rows = rowMatches
            .Select(m => m.Groups["row"].Value)
            .Select(row => Regex.Matches(row, "<td class=\"govuk-table__cell\">(?<cell>.*?)</td>", RegexOptions.Singleline)
                .Select(c => c.Groups["cell"].Value.Trim())
                .ToList())
            .Where(cells => cells.Count >= 3)
            .ToList();

        var valuesInOrder = (sortBy == "schemeName" ? rows.Select(r => r[2]) : rows.Select(r => r[0])).ToList();
        var firstIndex = valuesInOrder.FindIndex(v => v.Contains(firstValue, StringComparison.Ordinal));
        var secondIndex = valuesInOrder.FindIndex(v => v.Contains(secondValue, StringComparison.Ordinal));

        Assert.True(firstIndex >= 0 && secondIndex >= 0,
            $"Expected both '{firstValue}' and '{secondValue}' to appear in the rendered table column for {sortBy}.");
        Assert.True(firstIndex < secondIndex,
            $"Expected '{firstValue}' to appear before '{secondValue}' when sorted ascending by {sortBy}.");
    }

    [Fact]
    public async Task Index_NoSortRequested_OrdersByReferenceAscendingWithNoSortIndicator()
    {
        var apiClient = new FakeDistributionApiClient
        {
            Tabulations = new PublishedTabulationSummaryListResponse(
            [
                Summary(Guid.NewGuid(), "D1a/00002", "TB", "TB", "Summary B", new DateTime(2026, 5, 1), 2026, 5),
                Summary(Guid.NewGuid(), "D1a/00001", "BT", "Brucella", "Summary A", new DateTime(2026, 4, 1), 2026, 4),
            ])
        };
        var client = CreateClient(apiClient);
        var cookies = await SignInAsync(client, "Participant,Viewer", participantId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(client, HttpMethod.Get, "/Tabulation/Index", cookies);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(body.IndexOf("D1a/00001", StringComparison.Ordinal) < body.IndexOf("D1a/00002", StringComparison.Ordinal));
        Assert.DoesNotContain("govuk-visually-hidden\">, sorted", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Index_InvalidSortAndPageSizeValues_FallBackToDefaults()
    {
        var apiClient = new FakeDistributionApiClient
        {
            Tabulations = new PublishedTabulationSummaryListResponse(
                [Summary(Guid.NewGuid(), "D1a/00001", "BT", "Brucella", "Summary", new DateTime(2026, 5, 1), 2026, 5)])
        };
        var client = CreateClient(apiClient);
        var cookies = await SignInAsync(client, "Participant,Viewer", participantId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(
            client, HttpMethod.Get, "/Tabulation/Index?sortBy=notAColumn&sortDir=sideways&pageSize=999", cookies);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Attachment_ApiResolvesTheFile_ReturnsItWithContentDisposition()
    {
        var apiClient = new FakeDistributionApiClient
        {
            Attachment = new TabulationAttachmentFile([1, 2, 3], "application/pdf", "attachment; filename=report.pdf")
        };
        var client = CreateClient(apiClient);
        var cookies = await SignInAsync(client, "Participant,Viewer", participantId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(
            client, HttpMethod.Get, $"/Tabulation/Attachment?publishedTabulationId={Guid.NewGuid()}&attachmentId={Guid.NewGuid()}", cookies);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.ToString());
        Assert.Equal("attachment; filename=report.pdf", response.Content.Headers.ContentDisposition?.ToString());
        Assert.Equal(new byte[] { 1, 2, 3 }, await response.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Attachment_ApiResolvesNothingForThisUser_RendersNotFound()
    {
        var apiClient = new FakeDistributionApiClient { Attachment = null };
        var client = CreateClient(apiClient);
        var cookies = await SignInAsync(client, "Participant,Viewer", participantId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(
            client, HttpMethod.Get, $"/Tabulation/Attachment?publishedTabulationId={Guid.NewGuid()}&attachmentId={Guid.NewGuid()}", cookies);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Index_UnresolvedUser_IsForbidden()
    {
        var client = CreateClient(new FakeDistributionApiClient());
        var cookies = await SignInAsync(client, roles: "");

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(client, HttpMethod.Get, "/Tabulation/Index", cookies);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task HomeQuickLinkCard_ViewReports_NavigatesToRealTabulationControllerNotComingSoon()
    {
        var client = CreateClient(new FakeDistributionApiClient());
        var cookies = await SignInAsync(client, "Viewer", viewerId: Guid.NewGuid());

        var response = await CookieForwardingHttpClient.SendWithCookiesAsync(client, HttpMethod.Get, "/Home/Index", cookies);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("/Tabulation/Index", body);
    }
}
