using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;
using PTL.Contracts.Lookup;
using PTL.Contracts.Scheme;
using PTL.Contracts.Search;
using PTL.InternalWeb.AuditReason;
using PTL.InternalWeb.Confirmation;
using PTL.InternalWeb.Tests.TestSupport;
using PTL.SharedUI.Notifications;
using SchemeFormViewModel = PTL.InternalWeb.Features.Scheme.SchemeFormViewModel;

namespace PTL.InternalWeb.Tests.Features.Scheme;

public partial class SchemeControllerTests
{
    private static PTL.InternalWeb.Features.Scheme.SchemeController CreateController(FakeSchemeApiClient apiClient, FakeLookupApiClient? lookupApiClient = null, FakeSearchApiClient? searchApiClient = null) =>
        new(apiClient, lookupApiClient ?? new FakeLookupApiClient(), searchApiClient ?? new FakeSearchApiClient(), NullLogger<PTL.InternalWeb.Features.Scheme.SchemeController>.Instance);

    private static SchemeResponse SampleScheme(Guid schemeId, Guid sharedId, bool isReadOnly = false) => new(
        schemeId, sharedId, DateTime.UtcNow.Year + 1, "PT1234", "Test Scheme", Guid.NewGuid(), Guid.NewGuid(), null,
        true, false, false, false, false, false, false, false, false, false, false, false, false,
        0, Guid.NewGuid(), 5, 12345, "UK", 10, string.Empty, false, null, null, string.Empty,
        false, false, false, false, false, false, false,
        "Biological samples", false, null, "Instructions", false, false, false,
        null, null, null, null, false, false, null, null, null, null, null,
        DateTime.UtcNow, isReadOnly);

    [Fact]
    public async Task Index_ReturnsEverySchemeFamily()
    {
        var sharedId = Guid.NewGuid();
        var schemeId = Guid.NewGuid();
        var apiClient = new FakeSchemeApiClient
        {
            SearchResponse = new SchemeSearchResponse([new SchemeSummaryResponse(sharedId, 2027, schemeId, "PT1234", "Test Scheme", null, null, null, null, null, null, "PT1234", "Test Scheme")], 1, 1, 15)
        };
        var controller = CreateController(apiClient);

        var result = await controller.Index(1, 15, CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<PTL.InternalWeb.Features.Scheme.SchemeListViewModel>(view.Model);
        var scheme = Assert.Single(model.Schemes);
        Assert.Equal("PT1234", scheme.Identifier);
        Assert.Equal(1, model.TotalCount);
        Assert.Equal(15, model.PageSize);
    }

    [Fact]
    public async Task PrintableSchemes_ReturnsEverySchemeFamilyWithNoSearchTerm()
    {
        var sharedId = Guid.NewGuid();
        var schemeId = Guid.NewGuid();
        var apiClient = new FakeSchemeApiClient
        {
            SearchResponse = new SchemeSearchResponse([new SchemeSummaryResponse(sharedId, 2027, schemeId, "PT1234", "Test Scheme", null, null, null, null, null, null, "PT1234", "Test Scheme")], 1, 1, 25)
        };
        var controller = CreateController(apiClient);

        var result = await controller.PrintableSchemes(1, 25, CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<PTL.InternalWeb.Features.Scheme.SchemeListViewModel>(view.Model);
        Assert.Single(model.Schemes);
    }

    [Fact]
    public async Task PrintableScheme_UnknownScheme_ReturnsNotFound()
    {
        var controller = CreateController(new FakeSchemeApiClient { SchemeResponse = null });

        var result = await controller.PrintableScheme(Guid.NewGuid(), CancellationToken.None);

        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task PrintableScheme_ExistingScheme_ReturnsWorksheetModel()
    {
        var schemeId = Guid.NewGuid();
        var controller = CreateController(new FakeSchemeApiClient { SchemeResponse = SampleScheme(schemeId, Guid.NewGuid()) });

        var result = await controller.PrintableScheme(schemeId, CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<PTL.InternalWeb.Features.Scheme.PrintableSchemeWorksheet>(view.Model);
        Assert.Equal("PT1234: Test Scheme", model.SchemeHeading);
    }

    [Fact]
    public async Task Index_ListsSchemesWithoutAnySearchTerm()
    {
        var apiClient = new FakeSchemeApiClient
        {
            SearchResponse = new SchemeSearchResponse([], 0, 1, 20)
        };
        var controller = CreateController(apiClient);

        await controller.Index(1, 20, CancellationToken.None);

        Assert.Null(apiClient.LastFamiliesSearchTerm);
    }

    [Fact]
    public async Task Search_NotYetSearched_ShowsOnlyTheSearchBox()
    {
        var search = new FakeSearchApiClient();
        var controller = CreateController(new FakeSchemeApiClient(), searchApiClient: search);

        var result = await controller.Search(null, false, CancellationToken.None);

        var model = Assert.IsType<PTL.InternalWeb.Features.Scheme.SchemeSearchViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Null(model.Results);
        Assert.Empty(search.SchemeSearches);
    }

    [Fact]
    public async Task Search_Searched_PassesTheNameAndReturnsTheResults()
    {
        var schemeId = Guid.NewGuid();
        var search = new FakeSearchApiClient
        {
            SchemeResults = [new SchemeNameSearchResultResponse(schemeId, "Salmonella", "PT1234", "2026/27")]
        };
        var controller = CreateController(new FakeSchemeApiClient(), searchApiClient: search);

        var result = await controller.Search("salmon", true, CancellationToken.None);

        var model = Assert.IsType<PTL.InternalWeb.Features.Scheme.SchemeSearchViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal("salmon", model.SchemeName);
        Assert.Equal(schemeId, Assert.Single(model.Results!).SchemeId);
        Assert.Equal("salmon", Assert.Single(search.SchemeSearches).SchemeName);
    }

    [Fact]
    public async Task Search_SearchedWithBlankName_StillSearchesAndListsEveryScheme()
    {
        var search = new FakeSearchApiClient
        {
            SchemeResults = [new SchemeNameSearchResultResponse(Guid.NewGuid(), "Salmonella", "PT1234", "2026/27")]
        };
        var controller = CreateController(new FakeSchemeApiClient(), searchApiClient: search);

        var result = await controller.Search(string.Empty, true, CancellationToken.None);

        var model = Assert.IsType<PTL.InternalWeb.Features.Scheme.SchemeSearchViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Single(model.Results!);
        Assert.Single(search.SchemeSearches);
    }

    [Fact]
    public async Task Search_NameLongerThanLegacyMaxLength_ReturnsAnErrorWithoutSearching()
    {
        var search = new FakeSearchApiClient();
        var controller = CreateController(new FakeSchemeApiClient(), searchApiClient: search);

        var result = await controller.Search(new string('a', 101), true, CancellationToken.None);

        var model = Assert.IsType<PTL.InternalWeb.Features.Scheme.SchemeSearchViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Null(model.Results);
        Assert.Empty(search.SchemeSearches);
        Assert.Equal("Scheme Name must be 100 characters or fewer", Assert.Single(controller.ModelState["schemeName"]!.Errors).ErrorMessage);
    }

    [Fact]
    public async Task Details_UnknownScheme_ReturnsNotFound()
    {
        var controller = CreateController(new FakeSchemeApiClient { SchemeResponse = null });

        var result = await controller.Details(Guid.NewGuid(), CancellationToken.None);

        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task Details_ExistingScheme_ReturnsViewWithModel()
    {
        var schemeId = Guid.NewGuid();
        var controller = CreateController(new FakeSchemeApiClient { SchemeResponse = SampleScheme(schemeId, Guid.NewGuid()) });

        var result = await controller.Details(schemeId, CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<PTL.InternalWeb.Features.Scheme.SchemeFormViewModel>(view.Model);
        Assert.Equal(schemeId, model.SchemeId);
        Assert.True(model.IsViewMode);
    }

    // ITHC-001: view mode renders the instructions as HTML, and legacy stored them unsanitised.
    [Fact]
    public async Task Details_SanitisesTheInstructionsViewModeRendersAsHtml()
    {
        var schemeId = Guid.NewGuid();
        var scheme = SampleScheme(schemeId, Guid.NewGuid()) with { Instructions = "<p>Keep</p><script>alert(1)</script><img src=x onerror=alert(1)>" };
        var controller = CreateController(new FakeSchemeApiClient { SchemeResponse = scheme });

        var result = await controller.Details(schemeId, CancellationToken.None);

        var model = Assert.IsType<PTL.InternalWeb.Features.Scheme.SchemeFormViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal("<p>Keep</p>alert(1)", model.Instructions);
    }

    [Fact]
    public async Task Renew_UnknownScheme_ReturnsNotFound()
    {
        var controller = CreateController(new FakeSchemeApiClient { RenewResponse = null });

        var result = await controller.Renew(Guid.NewGuid(), CancellationToken.None);

        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task Renew_ExistingScheme_ReturnsCreateViewWithDraftKeepingTheFamilyButNoSchemeId()
    {
        var sharedId = Guid.NewGuid();
        var renewed = SampleScheme(Guid.Empty, sharedId) with { YearId = 2028 };
        var controller = CreateController(new FakeSchemeApiClient { RenewResponse = renewed });

        var result = await controller.Renew(Guid.NewGuid(), CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal("Create", view.ViewName);
        var model = Assert.IsType<PTL.InternalWeb.Features.Scheme.SchemeFormViewModel>(view.Model);
        Assert.Null(model.SchemeId);
        Assert.Equal(sharedId, model.SharedId);
        Assert.Equal(2028, model.YearId);
    }

    [Fact]
    public async Task History_ReturnsViewWithHistory()
    {
        var sharedId = Guid.NewGuid();
        var apiClient = new FakeSchemeApiClient
        {
            HistoryResponse = [new SchemeHistoryResponse(Guid.NewGuid(), sharedId, 2027, "PT1234", "Test Scheme")]
        };
        var controller = CreateController(apiClient);

        var result = await controller.History(sharedId, CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<IReadOnlyList<PTL.InternalWeb.Features.Scheme.SchemeHistoryRowViewModel>>(view.Model, exactMatch: false);
        Assert.Single(model);
    }

    [Fact]
    public async Task History_FormatsYearAsTheLegacyFinancialYearLabel()
    {
        var sharedId = Guid.NewGuid();
        var apiClient = new FakeSchemeApiClient
        {
            HistoryResponse = [new SchemeHistoryResponse(Guid.NewGuid(), sharedId, 2026, "PT1234", "Test Scheme")]
        };
        var lookupApiClient = new FakeLookupApiClient { AllYears = [new YearResponse(2026, "2026/27")] };
        var controller = CreateController(apiClient, lookupApiClient);

        var result = await controller.History(sharedId, CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<IReadOnlyList<PTL.InternalWeb.Features.Scheme.SchemeHistoryRowViewModel>>(view.Model, exactMatch: false);
        Assert.Equal("2026/27", Assert.Single(model).YearLabel);
    }

    [Fact]
    public async Task Create_Get_ReturnsFormViewModel()
    {
        var controller = CreateController(new FakeSchemeApiClient());

        var result = await controller.Create(cancellationToken: CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        Assert.IsType<PTL.InternalWeb.Features.Scheme.SchemeFormViewModel>(view.Model);
    }

    // The form's lookups used to run one after another; each Edit, Create and failed save paid for all of them in turn.
    [Fact]
    public async Task Create_Get_LoadsTheFormLookupsConcurrently()
    {
        var lookup = new FakeLookupApiClient { CallDelay = TimeSpan.FromMilliseconds(150) };
        var controller = CreateController(new FakeSchemeApiClient(), lookup);

        await controller.Create(cancellationToken: CancellationToken.None);

        Assert.True(lookup.MaxInFlight >= 10, $"Expected the lookups to overlap, but at most {lookup.MaxInFlight} ran at once.");
    }

    [Fact]
    public async Task Create_Get_DefaultsToNextYearAndDerivesStartDate()
    {
        var lookup = new FakeLookupApiClient
        {
            Years = [new PTL.Contracts.Lookup.YearResponse(2025, "2025/26"), new PTL.Contracts.Lookup.YearResponse(2026, "2026/27")],
            AllYears = [new PTL.Contracts.Lookup.YearResponse(2025, "2025/26"), new PTL.Contracts.Lookup.YearResponse(2026, "2026/27")],
            SystemSettings = new PTL.Contracts.Lookup.SystemSettingsResponse(string.Empty, new DateTime(2025, 4, 1))
        };
        var controller = CreateController(new FakeSchemeApiClient(), lookup);

        var result = await controller.Create(cancellationToken: CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<PTL.InternalWeb.Features.Scheme.SchemeFormViewModel>(view.Model);
        Assert.Equal(2026, model.YearId);
        Assert.Equal("2026/27", model.YearLabel);
        Assert.Equal(new DateTime(2026, 4, 1), model.StartDate);
    }

    [Fact]
    public async Task Create_Get_LocksMonthsWhoseDistributionIsAlreadyInitialised()
    {
        var lookup = new FakeLookupApiClient
        {
            Years = [new PTL.Contracts.Lookup.YearResponse(2025, "2025/26"), new PTL.Contracts.Lookup.YearResponse(2026, "2026/27")],
            SchemeMonthEditability = new PTL.Contracts.Scheme.SchemeMonthEditabilityResponse(
                Jan: true, Feb: true, Mar: true, Apr: true, May: true, Jun: false,
                Jul: true, Aug: true, Sep: true, Oct: true, Nov: true, Dec: true)
        };
        var controller = CreateController(new FakeSchemeApiClient(), lookup);

        var result = await controller.Create(cancellationToken: CancellationToken.None);

        var model = Assert.IsType<PTL.InternalWeb.Features.Scheme.SchemeFormViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.False(model.CanEditJun);
        Assert.True(model.CanEditApr);
    }

    // AC (stories 744589, 744593): "Given a test type/criterion item is marked No Longer in Use,
    // When a new scheme/test is configured, Then the retired item is not offered for selection but
    // remains visible on existing schemes." FakeLookupApiClient.GetSchemeItemTypesAsync returns the
    // same list for every SchemeItemTypeKind, so this also confirms the filter is scoped to
    // TestType/CriterionItemType only - a retired item of a different kind (here simulated via the
    // same fake list) is not expected to be dropped from a kind the filter doesn't apply to yet.
    [Fact]
    public async Task Create_Get_ExcludesNoLongerInUseItemTypesFromAddDropdownsButKeepsCategoryItemsUnfiltered()
    {
        var activeId = Guid.NewGuid();
        var retiredId = Guid.NewGuid();
        var lookup = new FakeLookupApiClient
        {
            SchemeItemTypes =
            [
                new PTL.Contracts.Lookup.SchemeItemTypeResponse(activeId, "Chemical", false),
                new PTL.Contracts.Lookup.SchemeItemTypeResponse(retiredId, "Retired Test", true)
            ]
        };
        var controller = CreateController(new FakeSchemeApiClient(), lookup);

        var result = await controller.Create(cancellationToken: CancellationToken.None);

        var model = Assert.IsType<PTL.InternalWeb.Features.Scheme.SchemeFormViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Contains(model.TestTypeOptions, o => o.Value == activeId.ToString());
        Assert.DoesNotContain(model.TestTypeOptions, o => o.Value == retiredId.ToString());
        Assert.Contains(model.CriterionItemTypeOptions, o => o.Value == activeId.ToString());
        Assert.DoesNotContain(model.CriterionItemTypeOptions, o => o.Value == retiredId.ToString());

        // AC: "Given an item is marked No Longer in Use, When a new test is configured, Then the
        // item is not offered for selection" - story 744590.
        Assert.Contains(model.ResultItemTypeOptions, o => o.Value == activeId.ToString());
        Assert.DoesNotContain(model.ResultItemTypeOptions, o => o.Value == retiredId.ToString());

        // AC: "Given a method item is marked No Longer in Use, When an existing scheme referencing
        // it is opened, Then the item remains visible on that scheme" - story 744591. Covered here
        // via the mirror-image assertion: the Add dropdown excludes it (this was the final of the
        // 5 SchemeItemTypeKind values to need the fix), while namesByKind (not exercised by this
        // dropdown-only test) stays unfiltered by construction - see
        // SchemeController.PopulateTestItemTypeOptionsAsync remarks.
        Assert.Contains(model.MethodItemTypeOptions, o => o.Value == activeId.ToString());
        Assert.DoesNotContain(model.MethodItemTypeOptions, o => o.Value == retiredId.ToString());

        // Category Item Type dropdown is unaffected by the TestType/CriterionItemType/
        // TestResultItemType-only fix - see SchemeController.PopulateTestItemTypeOptionsAsync remarks.
        Assert.Contains(model.CategoryItemTypeOptions, o => o.Value == retiredId.ToString());
    }

    [Fact]
    public async Task CreateForCurrentYear_Get_DefaultsToCurrentYearAndRendersTheCreateView()
    {
        var lookup = new FakeLookupApiClient
        {
            Years = [new PTL.Contracts.Lookup.YearResponse(2025, "2025/26"), new PTL.Contracts.Lookup.YearResponse(2026, "2026/27")],
            AllYears = [new PTL.Contracts.Lookup.YearResponse(2025, "2025/26"), new PTL.Contracts.Lookup.YearResponse(2026, "2026/27")],
            SystemSettings = new PTL.Contracts.Lookup.SystemSettingsResponse(string.Empty, new DateTime(2025, 4, 1))
        };
        var controller = CreateController(new FakeSchemeApiClient(), lookup);

        var result = await controller.CreateForCurrentYear(CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<PTL.InternalWeb.Features.Scheme.SchemeFormViewModel>(view.Model);
        Assert.Equal(2025, model.YearId);
        Assert.Equal("2025/26", model.YearLabel);

        // Both entry points share the one Create form, as both legacy menu items share Scheme.aspx.
        Assert.Equal("Create", view.ViewName);
    }

    [Fact]
    public async Task Edit_Get_KeepsSampleNoSequenceAndDerivesStartDate()
    {
        var schemeId = Guid.NewGuid();
        var scheduleId = Guid.NewGuid();
        var scheme = SampleScheme(schemeId, Guid.NewGuid()) with { YearId = 2026, ScheduleId = scheduleId, SampleNoSequence = 7 };
        var lookup = new FakeLookupApiClient
        {
            Years = [new PTL.Contracts.Lookup.YearResponse(2025, "2025/26"), new PTL.Contracts.Lookup.YearResponse(2026, "2026/27")],
            SystemSettings = new PTL.Contracts.Lookup.SystemSettingsResponse(string.Empty, new DateTime(2025, 4, 1)),
            Schedules = [new PTL.Contracts.Lookup.ScheduleResponse(scheduleId, "Routine")]
        };
        var controller = CreateController(new FakeSchemeApiClient { SchemeResponse = scheme }, lookup);

        var result = await controller.Edit(schemeId, CancellationToken.None);

        var model = Assert.IsType<PTL.InternalWeb.Features.Scheme.SchemeFormViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(7, model.SampleNoSequence);

        // SampleScheme selects April only, and April is on or after the contract start month.
        Assert.Equal(new DateTime(2026, 4, 1), model.StartDate);
    }

    [Fact]
    public async Task Create_Post_InvalidModelState_ReturnsViewWithModel()
    {
        var controller = CreateController(new FakeSchemeApiClient());
        controller.ModelState.AddModelError("Identifier", "Enter the scheme identifier.");
        var model = new PTL.InternalWeb.Features.Scheme.SchemeFormViewModel();

        var result = await controller.Create(model, cancellationToken: CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Same(model, view.Model);
    }

    [Fact]
    public async Task Create_Post_ZeroPriceTypedAsPoundsAndPence_IsAccepted()
    {
        var apiClient = new FakeSchemeApiClient
        {
            SaveResult = new SchemeSaveResult(true, SampleScheme(Guid.NewGuid(), Guid.NewGuid()), new Dictionary<string, string[]>())
        };
        var controller = CreateController(apiClient);
        controller.ModelState.SetModelValue("Prices[0].Price", "0.00", "0.00");
        controller.ModelState.MarkFieldValid("Prices[0].Price");
        var model = new PTL.InternalWeb.Features.Scheme.SchemeFormViewModel { YearId = 2027, Prices = [new() { CurrencyId = Guid.NewGuid(), Price = 0m }] };

        var result = await controller.Create(model, cancellationToken: CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.True(controller.ModelState.IsValid);
    }

    [Fact]
    public async Task Create_Post_BareZeroPrice_IsRejectedLikeLegacy()
    {
        var controller = CreateController(new FakeSchemeApiClient());
        controller.ModelState.SetModelValue("Prices[0].Price", "0", "0");
        var model = new PTL.InternalWeb.Features.Scheme.SchemeFormViewModel { YearId = 2027, Prices = [new() { CurrencyId = Guid.NewGuid(), Price = 0m }] };

        var result = await controller.Create(model, cancellationToken: CancellationToken.None);

        Assert.IsType<ViewResult>(result);
        Assert.Equal("Price must be positive", Assert.Single(controller.ModelState["Prices[0].Price"]!.Errors).ErrorMessage);
    }

    [Theory]
    [InlineData("0.0")]
    [InlineData("12.5")]
    [InlineData("12.345")]
    public async Task Create_Post_PriceNotWholeOrTwoDecimals_IsRejectedAsInvalidNumber(string typed)
    {
        var controller = CreateController(new FakeSchemeApiClient());
        controller.ModelState.SetModelValue("Prices[0].Price", typed, typed);
        var model = new PTL.InternalWeb.Features.Scheme.SchemeFormViewModel { YearId = 2027, Prices = [new() { CurrencyId = Guid.NewGuid(), Price = decimal.Parse(typed, System.Globalization.CultureInfo.InvariantCulture) }] };

        var result = await controller.Create(model, cancellationToken: CancellationToken.None);

        Assert.IsType<ViewResult>(result);
        Assert.Equal("Invalid Number", Assert.Single(controller.ModelState["Prices[0].Price"]!.Errors).ErrorMessage);
    }

    [Theory]
    [InlineData("0.00")]
    [InlineData("12")]
    [InlineData("12.50")]
    [InlineData(".50")]
    public async Task Create_Post_PriceWholeOrTwoDecimals_IsAccepted(string typed)
    {
        var apiClient = new FakeSchemeApiClient
        {
            SaveResult = new SchemeSaveResult(true, SampleScheme(Guid.NewGuid(), Guid.NewGuid()), new Dictionary<string, string[]>())
        };
        var controller = CreateController(apiClient);
        controller.ModelState.SetModelValue("Prices[0].Price", typed, typed);
        controller.ModelState.MarkFieldValid("Prices[0].Price");
        var model = new PTL.InternalWeb.Features.Scheme.SchemeFormViewModel { YearId = 2027, Prices = [new() { CurrencyId = Guid.NewGuid(), Price = decimal.Parse(typed, System.Globalization.CultureInfo.InvariantCulture) }] };

        var result = await controller.Create(model, cancellationToken: CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
    }

    [Fact]
    public async Task Edit_Post_BareZeroPrice_IsRejectedLikeLegacy()
    {
        var controller = CreateController(new FakeSchemeApiClient());
        controller.ModelState.SetModelValue("Prices[0].Price", "0", "0");
        var model = new PTL.InternalWeb.Features.Scheme.SchemeFormViewModel { YearId = 2027, Prices = [new() { CurrencyId = Guid.NewGuid(), Price = 0m }] };

        var result = await controller.Edit(Guid.NewGuid(), model, cancellationToken: CancellationToken.None);

        Assert.IsType<ViewResult>(result);
        Assert.False(controller.ModelState.IsValid);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(12.5, true)]
    [InlineData(-1, false)]
    public void Price_RangeAllowsZeroButNotNegatives(double value, bool valid)
    {
        var range = (System.ComponentModel.DataAnnotations.RangeAttribute)Attribute.GetCustomAttribute(
            typeof(PTL.InternalWeb.Features.Scheme.SchemeCurrencyPriceViewModel).GetProperty(nameof(PTL.InternalWeb.Features.Scheme.SchemeCurrencyPriceViewModel.Price))!,
            typeof(System.ComponentModel.DataAnnotations.RangeAttribute))!;

        Assert.Equal(valid, range.IsValid((decimal)value));
    }

    [Fact]
    public async Task Create_Post_ApiFailure_AddsErrorsAndReturnsView()
    {
        var apiClient = new FakeSchemeApiClient
        {
            SaveResult = new SchemeSaveResult(false, null, new Dictionary<string, string[]> { ["Identifier"] = ["Identifier must match the format PT followed by 4 digits (e.g. PT1234)."] })
        };
        var controller = CreateController(apiClient);
        var model = new PTL.InternalWeb.Features.Scheme.SchemeFormViewModel { YearId = 2027 };

        var result = await controller.Create(model, cancellationToken: CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        Assert.False(controller.ModelState.IsValid);
        Assert.Same(model, view.Model);
    }

    [Fact]
    public async Task Create_Post_Success_RedirectsToIndex()
    {
        var schemeId = Guid.NewGuid();
        var apiClient = new FakeSchemeApiClient
        {
            SaveResult = new SchemeSaveResult(true, SampleScheme(schemeId, Guid.NewGuid()), new Dictionary<string, string[]>())
        };
        var controller = CreateController(apiClient);
        var model = new PTL.InternalWeb.Features.Scheme.SchemeFormViewModel { YearId = 2027, Identifier = "PT1234", Name = "Test Scheme" };

        var result = await controller.Create(model, cancellationToken: CancellationToken.None);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Index", redirect.ActionName);
        Assert.Null(redirect.RouteValues);
    }

    [Fact]
    public async Task Edit_Get_UnknownScheme_ReturnsNotFound()
    {
        var controller = CreateController(new FakeSchemeApiClient { SchemeResponse = null });

        var result = await controller.Edit(Guid.NewGuid(), CancellationToken.None);

        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task Edit_Get_ExistingScheme_ReturnsFormViewModel()
    {
        var schemeId = Guid.NewGuid();
        var controller = CreateController(new FakeSchemeApiClient { SchemeResponse = SampleScheme(schemeId, Guid.NewGuid()) });

        var result = await controller.Edit(schemeId, CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<PTL.InternalWeb.Features.Scheme.SchemeFormViewModel>(view.Model);
        Assert.Equal(schemeId, model.SchemeId);
    }

    [Fact]
    public async Task Edit_Post_Success_RedirectsToIndex()
    {
        var schemeId = Guid.NewGuid();
        var apiClient = new FakeSchemeApiClient
        {
            SaveResult = new SchemeSaveResult(true, SampleScheme(schemeId, Guid.NewGuid()), new Dictionary<string, string[]>())
        };
        var controller = CreateController(apiClient);
        var model = new PTL.InternalWeb.Features.Scheme.SchemeFormViewModel { YearId = 2027, Identifier = "PT1234", Name = "Test Scheme" };

        var result = await controller.Edit(schemeId, model, cancellationToken: CancellationToken.None);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Index", redirect.ActionName);
        Assert.Null(redirect.RouteValues);
    }

    [Fact]
    public void ManageSchemes_ReturnsView()
    {
        var controller = CreateController(new FakeSchemeApiClient());

        var result = controller.ManageSchemes();

        Assert.IsType<ViewResult>(result);
    }

    [Fact]
    public async Task Create_Post_SuccessWithoutSchemePayload_ReturnsViewWithGenericError()
    {
        var apiClient = new FakeSchemeApiClient
        {
            SaveResult = new SchemeSaveResult(true, null, new Dictionary<string, string[]>())
        };
        var controller = CreateController(apiClient);
        var model = new PTL.InternalWeb.Features.Scheme.SchemeFormViewModel { YearId = 2027, Identifier = "PT1234", Name = "Test Scheme" };

        var result = await controller.Create(model, cancellationToken: CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Same(model, view.Model);
        Assert.Contains(
            controller.ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage),
            message => message == "The scheme could not be created.");
    }

    [Fact]
    public async Task Edit_Post_InvalidModelState_ReturnsViewWithModel()
    {
        var controller = CreateController(new FakeSchemeApiClient());
        controller.ModelState.AddModelError("Identifier", "Enter an identifier");
        var model = new PTL.InternalWeb.Features.Scheme.SchemeFormViewModel();

        var result = await controller.Edit(Guid.NewGuid(), model, cancellationToken: CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Same(model, view.Model);
    }

    [Fact]
    public async Task Edit_Post_ApiFailure_AddsErrorsAndReturnsView()
    {
        var apiClient = new FakeSchemeApiClient
        {
            SaveResult = new SchemeSaveResult(false, null, new Dictionary<string, string[]> { ["Identifier"] = ["Identifier is required"] })
        };
        var controller = CreateController(apiClient);
        var model = new PTL.InternalWeb.Features.Scheme.SchemeFormViewModel { YearId = 2027, Identifier = "PT1234", Name = "Test Scheme" };

        var result = await controller.Edit(Guid.NewGuid(), model, cancellationToken: CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Same(model, view.Model);
        Assert.False(controller.ModelState.IsValid);
    }

    [Fact]
    public async Task Edit_Get_ExistingScheme_MapsTheFullTestsAndTabulationsTree()
    {
        var schemeId = Guid.NewGuid();
        var testId = Guid.NewGuid();
        var resultItemId = Guid.NewGuid();
        var categoryId = Guid.NewGuid();
        var criterionId = Guid.NewGuid();
        var tabulationId = Guid.NewGuid();
        var currencyId = Guid.NewGuid();
        var viewerId = Guid.NewGuid();
        var scheme = SampleScheme(schemeId, Guid.NewGuid()) with
        {
            ViewerIds = [viewerId],
            Prices = [new SchemeCurrencyPriceResponse(Guid.NewGuid(), currencyId, 12.5m, "British Pound", "£")],
            Tests =
            [
                new SchemeTestResponse(
                    testId, Guid.NewGuid(), "Serology", 1,
                    ResultItems: [new SchemeTestItemResponse(resultItemId, Guid.NewGuid(), "Titre", 1)],
                    MethodItems: [],
                    Categories:
                    [
                        new SchemeCategoryItemResponse(categoryId, Guid.NewGuid(), "Accuracy", 1,
                            Criteria: [new SchemeTestItemResponse(criterionId, Guid.NewGuid(), "Within range", 1)])
                    ])
            ],
            Tabulations =
            [
                new SchemeTabulationResponse(tabulationId, "Published", false, false, false, true, true, [resultItemId], [])
            ]
        };
        var controller = CreateController(
            new FakeSchemeApiClient { SchemeResponse = scheme },
            new FakeLookupApiClient { Currencies = [new CurrencyResponse(currencyId, "British Pound", "£", "£ - British Pound")] });

        var result = await controller.Edit(schemeId, CancellationToken.None);

        var model = Assert.IsType<PTL.InternalWeb.Features.Scheme.SchemeFormViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(viewerId, Assert.Single(model.ViewerIds));
        Assert.Equal(12.5m, Assert.Single(model.Prices).Price);

        var test = Assert.Single(model.Tests);
        Assert.Equal("Serology", test.TestType);
        Assert.Equal("Titre", Assert.Single(test.ResultItems).Name);
        var category = Assert.Single(test.Categories);
        Assert.Equal("Accuracy", category.Name);
        Assert.Equal("Within range", Assert.Single(category.Criteria).Name);

        var tabulation = Assert.Single(model.Tabulations);
        Assert.Equal("Published", tabulation.Name);
        Assert.Equal(PTL.InternalWeb.Features.Scheme.SchemeTabulationAvailability.All, tabulation.Availability);
        Assert.Equal(resultItemId, Assert.Single(tabulation.ResultItemIds));
    }

    [Fact]
    public async Task Create_Post_TestCommand_MutatesTheStagedTreeAndRedisplaysWithoutSaving()
    {
        var apiClient = new FakeSchemeApiClient();
        var controller = CreateController(apiClient);
        var model = new PTL.InternalWeb.Features.Scheme.SchemeFormViewModel { YearId = 2027 };
        var testTypeId = Guid.NewGuid();

        var result = await controller.Create(model, testCommand: "add-test", selectedItemTypeId: testTypeId, cancellationToken: CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Same(model, view.Model);
        Assert.Equal(testTypeId, Assert.Single(model.Tests).TestTypeId);
    }

    [Fact]
    public async Task Create_Post_AddTest_ReadsTheItemTypeFromThePickerNamedForTheCommand()
    {
        var controller = CreateController(new FakeSchemeApiClient());
        var testTypeId = Guid.NewGuid();
        controller.ControllerContext = FormContext(("pick:add-test", testTypeId.ToString()), ("pick:add-category:0", Guid.NewGuid().ToString()));
        var model = new PTL.InternalWeb.Features.Scheme.SchemeFormViewModel { YearId = 2027 };

        var result = await controller.Create(model, testCommand: "add-test", cancellationToken: CancellationToken.None);

        Assert.IsType<ViewResult>(result);
        Assert.Equal(testTypeId, Assert.Single(model.Tests).TestTypeId);
    }

    [Fact]
    public async Task Edit_Post_AddResult_IgnoresThePickersOfOtherCommands()
    {
        var controller = CreateController(new FakeSchemeApiClient());
        controller.ControllerContext = FormContext(("pick:add-test", Guid.NewGuid().ToString()), ("pick:add-result:0", string.Empty));
        var model = new PTL.InternalWeb.Features.Scheme.SchemeFormViewModel { YearId = 2027 };
        model.Tests.Add(new PTL.InternalWeb.Features.Scheme.SchemeTestViewModel { TestTypeId = Guid.NewGuid(), TestType = "Serology" });

        await controller.Edit(Guid.NewGuid(), model, testCommand: "add-result:0", cancellationToken: CancellationToken.None);

        Assert.Empty(model.Tests[0].ResultItems);
    }

    [Fact]
    public async Task Create_Post_AddResult_UsesThePickerNamedForThatTestsCommand()
    {
        var controller = CreateController(new FakeSchemeApiClient());
        var itemTypeId = Guid.NewGuid();
        controller.ControllerContext = FormContext(("pick:add-result:0", itemTypeId.ToString()));
        var model = new PTL.InternalWeb.Features.Scheme.SchemeFormViewModel { YearId = 2027 };
        model.Tests.Add(new PTL.InternalWeb.Features.Scheme.SchemeTestViewModel { TestTypeId = Guid.NewGuid(), TestType = "Serology" });

        await controller.Create(model, testCommand: "add-result:0", cancellationToken: CancellationToken.None);

        Assert.Equal(itemTypeId, Assert.Single(model.Tests[0].ResultItems).ItemTypeId);
    }

    private static ControllerContext FormContext(params (string Key, string Value)[] fields)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.ContentType = "application/x-www-form-urlencoded";
        httpContext.Request.Form = new FormCollection(fields.ToDictionary(f => f.Key, f => new StringValues(f.Value)));
        return new ControllerContext { HttpContext = httpContext };
    }

    [Fact]
    public async Task Edit_Post_TestCommand_MutatesTheStagedTreeAndRedisplaysWithoutSaving()
    {
        var controller = CreateController(new FakeSchemeApiClient());
        var model = new PTL.InternalWeb.Features.Scheme.SchemeFormViewModel { YearId = 2027 };
        model.Tests.Add(new PTL.InternalWeb.Features.Scheme.SchemeTestViewModel { TestTypeId = Guid.NewGuid(), TestType = "Serology" });

        var result = await controller.Edit(Guid.NewGuid(), model, testCommand: "remove-test:0", confirmation: ConfirmationFlow.Confirmed, cancellationToken: CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Same(model, view.Model);
        Assert.Empty(model.Tests);
    }

    [Theory]
    [InlineData("remove-test:0", "Are you sure you want to remove this Test?")]
    [InlineData("remove-category:0:0", "Are you sure you want to remove this Category?")]
    public async Task Edit_Post_RemoveCommand_NotConfirmed_AsksFirstAndChangesNothing(string testCommand, string message)
    {
        var controller = CreateController(new FakeSchemeApiClient());
        var model = new PTL.InternalWeb.Features.Scheme.SchemeFormViewModel { YearId = 2027 };
        model.Tests.Add(new PTL.InternalWeb.Features.Scheme.SchemeTestViewModel { TestTypeId = Guid.NewGuid(), TestType = "Serology" });

        var result = await controller.Edit(Guid.NewGuid(), model, testCommand: testCommand, cancellationToken: CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal(ConfirmationFlow.ViewName, view.ViewName);
        var page = Assert.IsType<ConfirmationPageViewModel>(view.Model);
        Assert.Equal(message, page.Message);
        Assert.Null(page.CancelUrl);
        Assert.Single(model.Tests);
    }

    [Fact]
    public async Task Edit_Post_RemoveCommand_Declined_RedisplaysTheFormWithoutRemoving()
    {
        var controller = CreateController(new FakeSchemeApiClient());
        var model = new PTL.InternalWeb.Features.Scheme.SchemeFormViewModel { YearId = 2027 };
        model.Tests.Add(new PTL.InternalWeb.Features.Scheme.SchemeTestViewModel { TestTypeId = Guid.NewGuid(), TestType = "Serology" });

        var result = await controller.Edit(Guid.NewGuid(), model, testCommand: "remove-test:0", confirmation: ConfirmationFlow.Cancelled, cancellationToken: CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Same(model, view.Model);
        Assert.Single(model.Tests);
    }

    [Theory]
    [InlineData("remove-test:0", "Are you sure you want to remove this Test?")]
    [InlineData("remove-category:0:0", "Are you sure you want to remove this Category?")]
    public async Task Create_Post_RemoveCommand_NotConfirmed_AsksFirstAndChangesNothing(string testCommand, string message)
    {
        var controller = CreateController(new FakeSchemeApiClient());
        var model = new PTL.InternalWeb.Features.Scheme.SchemeFormViewModel { YearId = 2027 };
        model.Tests.Add(new PTL.InternalWeb.Features.Scheme.SchemeTestViewModel { TestTypeId = Guid.NewGuid(), TestType = "Serology" });

        var result = await controller.Create(model, testCommand: testCommand, cancellationToken: CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal(ConfirmationFlow.ViewName, view.ViewName);
        Assert.Equal(message, Assert.IsType<ConfirmationPageViewModel>(view.Model).Message);
        Assert.Single(model.Tests);
    }

    [Fact]
    public async Task Create_Post_RemoveCommand_Declined_RedisplaysTheFormWithoutRemoving()
    {
        var controller = CreateController(new FakeSchemeApiClient());
        var model = new PTL.InternalWeb.Features.Scheme.SchemeFormViewModel { YearId = 2027 };
        model.Tests.Add(new PTL.InternalWeb.Features.Scheme.SchemeTestViewModel { TestTypeId = Guid.NewGuid(), TestType = "Serology" });

        var result = await controller.Create(model, testCommand: "remove-test:0", confirmation: ConfirmationFlow.Cancelled, cancellationToken: CancellationToken.None);

        Assert.Same(model, Assert.IsType<ViewResult>(result).Model);
        Assert.Single(model.Tests);
    }

    [Fact]
    public async Task Edit_Post_NonRemoveCommand_DoesNotAsk()
    {
        var controller = CreateController(new FakeSchemeApiClient());
        var model = new PTL.InternalWeb.Features.Scheme.SchemeFormViewModel { YearId = 2027 };
        var testTypeId = Guid.NewGuid();

        var result = await controller.Edit(Guid.NewGuid(), model, testCommand: "add-test", selectedItemTypeId: testTypeId, cancellationToken: CancellationToken.None);

        Assert.Same(model, Assert.IsType<ViewResult>(result).Model);
        Assert.Single(model.Tests);
    }

    [Fact]
    public async Task Create_Get_NoYearsAvailable_LeavesYearIdAndYearLabelEmpty()
    {
        // Default FakeLookupApiClient: Years=[], AllYears=[], SystemSettings CurrentYearId/NextYearId=0.
        var controller = CreateController(new FakeSchemeApiClient());

        var result = await controller.Create(cancellationToken: CancellationToken.None);

        var model = Assert.IsType<PTL.InternalWeb.Features.Scheme.SchemeFormViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Null(model.YearId);
        Assert.Equal(string.Empty, model.YearLabel);
    }

    [Fact]
    public async Task CreateForCurrentYear_Get_NoYearsAvailable_LeavesYearIdEmpty()
    {
        var controller = CreateController(new FakeSchemeApiClient());

        var result = await controller.CreateForCurrentYear(CancellationToken.None);

        var model = Assert.IsType<PTL.InternalWeb.Features.Scheme.SchemeFormViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Null(model.YearId);
    }

    [Fact]
    public async Task Edit_Get_ExistingScheme_WithFullNestedCollectionsAndCanEditFlags_MapsEveryBranch()
    {
        var schemeId = Guid.NewGuid();
        var testId = Guid.NewGuid();
        var resultItemId = Guid.NewGuid();
        var methodItemId = Guid.NewGuid();
        var categoryId = Guid.NewGuid();
        var criterionId = Guid.NewGuid();
        var participantsOnlyTabulationId = Guid.NewGuid();
        var viewersOnlyTabulationId = Guid.NewGuid();
        var currencyId = Guid.NewGuid();
        var viewerId = Guid.NewGuid();
        var scheme = SampleScheme(schemeId, Guid.NewGuid()) with
        {
            ViewerIds = [viewerId],
            Prices = [new SchemeCurrencyPriceResponse(Guid.NewGuid(), currencyId, 12.5m, "British Pound", "£")],
            CanEdit = new SchemeMonthEditabilityResponse(
                Jan: false, Feb: true, Mar: true, Apr: true, May: true, Jun: true,
                Jul: true, Aug: true, Sep: true, Oct: true, Nov: true, Dec: true),
            Tests =
            [
                new SchemeTestResponse(
                    testId, Guid.NewGuid(), "Serology", 1,
                    ResultItems: [new SchemeTestItemResponse(resultItemId, Guid.NewGuid(), "Titre", 1)],
                    MethodItems: [new SchemeTestItemResponse(methodItemId, Guid.NewGuid(), "ELISA", 1)],
                    Categories:
                    [
                        new SchemeCategoryItemResponse(categoryId, Guid.NewGuid(), "Accuracy", 1,
                            Criteria: [new SchemeTestItemResponse(criterionId, Guid.NewGuid(), "Within range", 1)])
                    ])
            ],
            Tabulations =
            [
                new SchemeTabulationResponse(participantsOnlyTabulationId, "Participants Only", false, false, false, true, false, [resultItemId], [methodItemId]),
                new SchemeTabulationResponse(viewersOnlyTabulationId, "Viewers Only", false, false, false, false, true, [], [])
            ]
        };
        var controller = CreateController(
            new FakeSchemeApiClient { SchemeResponse = scheme },
            new FakeLookupApiClient { Currencies = [new CurrencyResponse(currencyId, "British Pound", "£", "£ - British Pound")] });

        var result = await controller.Edit(schemeId, CancellationToken.None);

        var model = Assert.IsType<PTL.InternalWeb.Features.Scheme.SchemeFormViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.False(model.CanEditJan);
        Assert.True(model.CanEditFeb);

        var test = Assert.Single(model.Tests);
        Assert.Equal("ELISA", Assert.Single(test.MethodItems).Name);

        Assert.Equal(2, model.Tabulations.Count);
        var participantsOnly = model.Tabulations.Single(t => t.TabulationId == participantsOnlyTabulationId);
        Assert.Equal(PTL.InternalWeb.Features.Scheme.SchemeTabulationAvailability.ParticipantsOnly, participantsOnly.Availability);
        var viewersOnly = model.Tabulations.Single(t => t.TabulationId == viewersOnlyTabulationId);
        Assert.Equal(PTL.InternalWeb.Features.Scheme.SchemeTabulationAvailability.ViewersAndTestConsultantsOnly, viewersOnly.Availability);
    }

    [Fact]
    public async Task Create_Post_Success_WithFullTestsAndTabulationsTree_MapsRequestPayloadCorrectly()
    {
        var schemeId = Guid.NewGuid();
        var apiClient = new FakeSchemeApiClient
        {
            SaveResult = new SchemeSaveResult(true, SampleScheme(schemeId, Guid.NewGuid()), new Dictionary<string, string[]>())
        };
        var controller = CreateController(apiClient);
        var testId = Guid.NewGuid();
        var resultItemId = Guid.NewGuid();
        var methodItemId = Guid.NewGuid();
        var categoryId = Guid.NewGuid();
        var criterionId = Guid.NewGuid();
        var model = new PTL.InternalWeb.Features.Scheme.SchemeFormViewModel { YearId = 2027, Identifier = "PT1234", Name = "Test Scheme" };
        model.Tests.Add(new PTL.InternalWeb.Features.Scheme.SchemeTestViewModel
        {
            TestId = testId,
            TestTypeId = Guid.NewGuid(),
            ResultItems = [new PTL.InternalWeb.Features.Scheme.SchemeTestItemViewModel { ItemId = resultItemId, ItemTypeId = Guid.NewGuid() }],
            MethodItems = [new PTL.InternalWeb.Features.Scheme.SchemeTestItemViewModel { ItemId = methodItemId, ItemTypeId = Guid.NewGuid() }],
            Categories =
            [
                new PTL.InternalWeb.Features.Scheme.SchemeCategoryItemViewModel
                {
                    CategoryItemId = categoryId,
                    CategoryItemTypeId = Guid.NewGuid(),
                    Criteria = [new PTL.InternalWeb.Features.Scheme.SchemeTestItemViewModel { ItemId = criterionId, ItemTypeId = Guid.NewGuid() }],
                }
            ],
        });
        model.Tabulations.Add(new PTL.InternalWeb.Features.Scheme.SchemeTabulationViewModel
        {
            Name = "Participants Only",
            Availability = PTL.InternalWeb.Features.Scheme.SchemeTabulationAvailability.ParticipantsOnly,
        });
        model.Tabulations.Add(new PTL.InternalWeb.Features.Scheme.SchemeTabulationViewModel
        {
            Name = "Viewers Only",
            Availability = PTL.InternalWeb.Features.Scheme.SchemeTabulationAvailability.ViewersAndTestConsultantsOnly,
        });

        var result = await controller.Create(model, cancellationToken: CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.NotNull(apiClient.LastCreateRequest);
        var request = apiClient.LastCreateRequest!;
        var test = Assert.Single(request.Tests!);
        Assert.Equal(resultItemId, Assert.Single(test.ResultItems).ItemId);
        Assert.Equal(methodItemId, Assert.Single(test.MethodItems).ItemId);
        var category = Assert.Single(test.Categories);
        Assert.Equal(criterionId, Assert.Single(category.Criteria).ItemId);

        Assert.Equal(2, request.Tabulations!.Count);
        var participantsOnly = request.Tabulations.Single(t => t.Name == "Participants Only");
        Assert.True(participantsOnly.AvailableToParticipants);
        Assert.False(participantsOnly.AvailableToViewers);
        var viewersOnly = request.Tabulations.Single(t => t.Name == "Viewers Only");
        Assert.False(viewersOnly.AvailableToParticipants);
        Assert.True(viewersOnly.AvailableToViewers);
    }

    [Fact]
    public async Task Edit_Get_PostedPriceMergesOntoItsCurrencyRow()
    {
        var schemeId = Guid.NewGuid();
        var currencyId = Guid.NewGuid();
        var schemeCurrencyId = Guid.NewGuid();
        var scheme = SampleScheme(schemeId, Guid.NewGuid()) with
        {
            Prices = [new SchemeCurrencyPriceResponse(schemeCurrencyId, currencyId, 42m, "British Pound", "£")]
        };
        var lookup = new FakeLookupApiClient
        {
            Currencies = [new CurrencyResponse(currencyId, "British Pound", "£", "£ - British Pound")]
        };
        var controller = CreateController(new FakeSchemeApiClient { SchemeResponse = scheme }, lookup);

        var result = await controller.Edit(schemeId, CancellationToken.None);

        var model = Assert.IsType<PTL.InternalWeb.Features.Scheme.SchemeFormViewModel>(Assert.IsType<ViewResult>(result).Model);
        var price = Assert.Single(model.Prices);
        Assert.Equal(schemeCurrencyId, price.SchemeCurrencyId);
        Assert.Equal(42m, price.Price);
        Assert.Equal("British Pound", price.CurrencyName);
    }

    private const string ReasonRequiredMessage = "The reason for these changes must be specified";
    private const string ReasonTooLongMessage = "Input can not exceed 2000 characters";
    private const string AuditObjectName = "Scheme PT1234: Test Scheme";

    private static SchemeFormViewModel AuditModel(bool isAuditStep, string? auditWhy = null) => new()
    {
        YearId = 2027,
        Identifier = "PT1234",
        Name = "Test Scheme",
        IsAuditStep = isAuditStep,
        AuditObjectName = isAuditStep ? AuditObjectName : null,
        AuditWhy = auditWhy,
    };

    private static SchemeSaveResult AuditRequired() =>
        new(false, null, new Dictionary<string, string[]>(), AuditReasonRequired: true, AuditObjectName: AuditObjectName);

    private static PTL.InternalWeb.Features.Scheme.SchemeController PostingController(FakeSchemeApiClient apiClient, params (string Key, string Value)[] fields)
    {
        var controller = CreateController(apiClient);
        var context = FormContext(fields);
        context.HttpContext.Request.PathBase = "/internal";
        context.HttpContext.Request.Path = "/Scheme/Edit/1";
        controller.ControllerContext = context;
        controller.Url = new FakeUrlHelper();
        controller.TempData = new TempDataDictionary(context.HttpContext, new FakeTempDataProvider());
        return controller;
    }

    [Fact]
    public async Task Edit_Post_ApiRequiresAnAuditReason_ShowsTheAuditPageAndSavesNothing()
    {
        var apiClient = new FakeSchemeApiClient { SaveResult = AuditRequired() };
        var controller = PostingController(
            apiClient,
            ("__RequestVerificationToken", "token"),
            ("IsAuditStep", "false"),
            ("AuditObjectName", string.Empty),
            ("AuditWhy", string.Empty),
            ("Name", "Test Scheme"),
            ("Tests[0].TestId", "abc"));
        var schemeId = Guid.NewGuid();

        var result = await controller.Edit(schemeId, AuditModel(isAuditStep: false), cancellationToken: CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal(AuditReasonFlow.ViewName, view.ViewName);
        var page = Assert.IsType<AuditReasonPageViewModel>(view.Model);
        Assert.Equal(AuditObjectName, page.AuditObjectName);
        Assert.Null(page.AuditWhy);
        Assert.Equal(controller.Url.Action(nameof(PTL.InternalWeb.Features.Scheme.SchemeController.Index)), page.CancelUrl);
        Assert.NotEqual(string.Empty, page.CancelUrl);
        Assert.Equal("/internal/Scheme/Edit/1", page.PostUrl);
        Assert.Equal([new("Name", "Test Scheme"), new("Tests[0].TestId", "abc")], page.Fields);
        Assert.Null(apiClient.LastUpdateRequest!.AuditWhy);
        Assert.Null(controller.TempData.GetNotification());
    }

    [Fact]
    public async Task Edit_Post_AuditStepWithAReason_SendsItToTheApiAndRedirectsToIndexWithANotification()
    {
        var schemeId = Guid.NewGuid();
        var apiClient = new FakeSchemeApiClient
        {
            SaveResult = new SchemeSaveResult(true, SampleScheme(schemeId, Guid.NewGuid()), new Dictionary<string, string[]>())
        };
        var controller = PostingController(apiClient);

        var result = await controller.Edit(schemeId, AuditModel(isAuditStep: true, auditWhy: "Reordered the tests"), cancellationToken: CancellationToken.None);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Index", redirect.ActionName);
        Assert.Null(redirect.RouteValues);
        Assert.Equal("Reordered the tests", apiClient.LastUpdateRequest!.AuditWhy);
        var notification = controller.TempData.GetNotification();
        Assert.Equal(NotificationType.Success, notification!.Type);
        Assert.Equal("Scheme updated successfully.", notification.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task Edit_Post_AuditStepWithoutAReason_ShowsTheAuditPageAgainWithoutCallingTheApi(string? reason)
    {
        var apiClient = new FakeSchemeApiClient();
        var controller = PostingController(apiClient);
        controller.ModelState.AddModelError(nameof(SchemeFormViewModel.AuditWhy), ReasonRequiredMessage);

        var result = await controller.Edit(Guid.NewGuid(), AuditModel(isAuditStep: true, auditWhy: reason), cancellationToken: CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal(AuditReasonFlow.ViewName, view.ViewName);
        var page = Assert.IsType<AuditReasonPageViewModel>(view.Model);
        Assert.Equal(AuditObjectName, page.AuditObjectName);
        Assert.Equal(reason, page.AuditWhy);
        Assert.Equal(ReasonRequiredMessage, Assert.Single(controller.ModelState[nameof(SchemeFormViewModel.AuditWhy)]!.Errors).ErrorMessage);
        Assert.Null(apiClient.LastUpdateRequest);
    }

    [Fact]
    public async Task Edit_Post_AuditStepWithNoObjectNameAndOnlyAReasonError_ShowsTheAuditPageWithAnEmptyObjectName()
    {
        var controller = PostingController(new FakeSchemeApiClient());
        controller.ModelState.AddModelError(nameof(SchemeFormViewModel.AuditWhy), ReasonRequiredMessage);
        var model = AuditModel(isAuditStep: true);
        model.AuditObjectName = null;

        var result = await controller.Edit(Guid.NewGuid(), model, cancellationToken: CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal(AuditReasonFlow.ViewName, view.ViewName);
        Assert.Equal(string.Empty, Assert.IsType<AuditReasonPageViewModel>(view.Model).AuditObjectName);
    }

    [Fact]
    public async Task Edit_Post_AuditPageWhenNoIndexUrlCanBeBuilt_HasAnEmptyCancelUrl()
    {
        var apiClient = new FakeSchemeApiClient { SaveResult = AuditRequired() };
        var controller = PostingController(apiClient);
        controller.Url = new NullActionUrlHelper();

        var result = await controller.Edit(Guid.NewGuid(), AuditModel(isAuditStep: false), cancellationToken: CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal(string.Empty, Assert.IsType<AuditReasonPageViewModel>(view.Model).CancelUrl);
    }

    private sealed class NullActionUrlHelper : IUrlHelper
    {
        public ActionContext ActionContext { get; } = new();

        public string? Action(UrlActionContext actionContext) => null;

        public string? Content(string? contentPath) => contentPath;

        public bool IsLocalUrl(string? url) => false;

        public string? Link(string? routeName, object? values) => null;

        public string? RouteUrl(UrlRouteContext routeContext) => null;
    }

    [Fact]
    public async Task Edit_Post_AuditStepReasonTooLongForTheModel_ShowsTheAuditPageAgain()
    {
        var controller = PostingController(new FakeSchemeApiClient());
        controller.ModelState.AddModelError(nameof(SchemeFormViewModel.AuditWhy), ReasonTooLongMessage);

        var result = await controller.Edit(Guid.NewGuid(), AuditModel(isAuditStep: true, auditWhy: new string('x', 2001)), cancellationToken: CancellationToken.None);

        Assert.Equal(AuditReasonFlow.ViewName, Assert.IsType<ViewResult>(result).ViewName);
    }

    [Fact]
    public async Task Edit_Post_AuditStepWhereTheApiRejectsOnlyTheReason_ShowsTheAuditPageAgain()
    {
        var apiClient = new FakeSchemeApiClient
        {
            SaveResult = new SchemeSaveResult(false, null, new Dictionary<string, string[]> { ["AuditWhy"] = [ReasonTooLongMessage] })
        };
        var controller = PostingController(apiClient);
        var model = AuditModel(isAuditStep: true, auditWhy: "kept reason");

        var result = await controller.Edit(Guid.NewGuid(), model, cancellationToken: CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal(AuditReasonFlow.ViewName, view.ViewName);
        var page = Assert.IsType<AuditReasonPageViewModel>(view.Model);
        Assert.Equal("kept reason", page.AuditWhy);
        Assert.Equal(AuditObjectName, page.AuditObjectName);
        Assert.Equal(ReasonTooLongMessage, Assert.Single(controller.ModelState[nameof(SchemeFormViewModel.AuditWhy)]!.Errors).ErrorMessage);
        Assert.True(model.IsAuditStep);
    }

    [Fact]
    public async Task Edit_Post_AuditStepWithAnotherInvalidField_ReturnsTheEditFormAndLeavesTheAuditStep()
    {
        var controller = PostingController(new FakeSchemeApiClient());
        controller.ModelState.AddModelError(nameof(SchemeFormViewModel.AuditWhy), ReasonRequiredMessage);
        controller.ModelState.AddModelError(nameof(SchemeFormViewModel.Identifier), "Enter an identifier");
        var model = AuditModel(isAuditStep: true);

        var result = await controller.Edit(Guid.NewGuid(), model, cancellationToken: CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Null(view.ViewName);
        Assert.Same(model, view.Model);
        Assert.False(model.IsAuditStep);
        Assert.Equal(ReasonRequiredMessage, Assert.Single(controller.ModelState[nameof(SchemeFormViewModel.AuditWhy)]!.Errors).ErrorMessage);
        Assert.Equal("Enter an identifier", Assert.Single(controller.ModelState[nameof(SchemeFormViewModel.Identifier)]!.Errors).ErrorMessage);
    }

    [Theory]
    [InlineData("Identifier")]
    [InlineData("")]
    public async Task Edit_Post_AuditStepWhereTheApiRejectsAnotherField_ReturnsTheEditForm(string otherKey)
    {
        var apiClient = new FakeSchemeApiClient
        {
            SaveResult = new SchemeSaveResult(false, null, new Dictionary<string, string[]>
            {
                ["AuditWhy"] = [ReasonTooLongMessage],
                [otherKey] = ["Rejected"],
            })
        };
        var controller = PostingController(apiClient);
        var model = AuditModel(isAuditStep: true, auditWhy: "reason");

        var result = await controller.Edit(Guid.NewGuid(), model, cancellationToken: CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Null(view.ViewName);
        Assert.Same(model, view.Model);
        Assert.False(model.IsAuditStep);
    }

    [Fact]
    public async Task Edit_Post_ReasonErrorOutsideTheAuditStep_ReturnsTheEditForm()
    {
        var controller = PostingController(new FakeSchemeApiClient());
        controller.ModelState.AddModelError(nameof(SchemeFormViewModel.AuditWhy), ReasonTooLongMessage);
        var model = AuditModel(isAuditStep: false, auditWhy: "x");

        var result = await controller.Edit(Guid.NewGuid(), model, cancellationToken: CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Null(view.ViewName);
        Assert.Same(model, view.Model);
    }

    [Fact]
    public async Task Edit_Post_ApiRejectsTheReasonOutsideTheAuditStep_ReturnsTheEditForm()
    {
        var apiClient = new FakeSchemeApiClient
        {
            SaveResult = new SchemeSaveResult(false, null, new Dictionary<string, string[]> { ["AuditWhy"] = [ReasonTooLongMessage] })
        };
        var controller = PostingController(apiClient);

        var result = await controller.Edit(Guid.NewGuid(), AuditModel(isAuditStep: false), cancellationToken: CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Null(view.ViewName);
    }

    [Fact]
    public async Task Create_Post_NeverShowsTheAuditPageAndSendsNoReason()
    {
        var apiClient = new FakeSchemeApiClient { SaveResult = AuditRequired() };
        var controller = PostingController(apiClient);
        var model = AuditModel(isAuditStep: false);

        var result = await controller.Create(model, cancellationToken: CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Null(view.ViewName);
        Assert.Same(model, view.Model);
        Assert.Null(apiClient.LastCreateRequest!.AuditWhy);
    }

    [Fact]
    public async Task Create_Post_Success_SendsNoReason()
    {
        var apiClient = new FakeSchemeApiClient
        {
            SaveResult = new SchemeSaveResult(true, SampleScheme(Guid.NewGuid(), Guid.NewGuid()), new Dictionary<string, string[]>())
        };
        var controller = PostingController(apiClient);

        var result = await controller.Create(AuditModel(isAuditStep: false), cancellationToken: CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Null(apiClient.LastCreateRequest!.AuditWhy);
    }
}
