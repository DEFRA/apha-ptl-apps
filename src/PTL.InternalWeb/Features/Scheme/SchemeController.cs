using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Extensions.Logging;
using PTL.ApiClient;
using PTL.Contracts.Lookup;
using PTL.Contracts.Scheme;
using PTL.Contracts.Search;
using PTL.Core.Scheme;
using PTL.InternalWeb.AuditReason;
using PTL.InternalWeb.Authorization;
using PTL.InternalWeb.Confirmation;
using PTL.SharedUI.Notifications;
using CoreScheme = PTL.Core.Scheme.Scheme;
using SchemeStartDate = PTL.Core.Scheme.SchemeStartDate;

namespace PTL.InternalWeb.Features.Scheme;

// Legacy "Scheme Admin" folder - requires the Scheme Admin role (PtlPolicies.SchemeAdmin).
[Authorize(Policy = PtlPolicies.SchemeAdmin)]
public class SchemeController(ISchemeApiClient schemeApiClient, ILookupApiClient lookupApiClient, ISearchApiClient searchApiClient, ILogger<SchemeController> logger) : Controller
{
    // The form for a closed-year (Previous Year) scheme: legacy opens the same page as for any other year,
    // with most of it locked and Apply and Back in place of Save and Cancel.
    private const string PreviousYearView = "PreviousYear";

    // Legacy Scheme.aspx has Apply beside Save on every tab: both save, but Apply stays on the scheme.
    private const string ApplyCommand = "apply";

    private static bool IsApply(string? command) => string.Equals(command, ApplyCommand, StringComparison.OrdinalIgnoreCase);

    private static readonly Action<ILogger, int, string?, int, int, Exception?> LogDisplayedSchemeListMessage =
        LoggerMessage.Define<int, string?, int, int>(
            LogLevel.Information,
            new EventId(1, nameof(LogDisplayedSchemeListMessage)),
            "Displayed scheme list: yearId={YearId} searchTerm={SearchTerm} page={Page} totalResults={TotalCount}");

    private static readonly Action<ILogger, Guid, Exception?> LogSchemeNotFoundMessage =
        LoggerMessage.Define<Guid>(
            LogLevel.Information,
            new EventId(2, nameof(LogSchemeNotFoundMessage)),
            "Scheme {SchemeId} not found");

    private static readonly Action<ILogger, Exception?> LogCreateFailedMessage =
        LoggerMessage.Define(
            LogLevel.Warning,
            new EventId(3, nameof(LogCreateFailedMessage)),
            "Create failed for scheme");

    private static readonly Action<ILogger, Guid, Exception?> LogCreatedSchemeMessage =
        LoggerMessage.Define<Guid>(
            LogLevel.Information,
            new EventId(4, nameof(LogCreatedSchemeMessage)),
            "Created scheme {SchemeId}");

    private static readonly Action<ILogger, Guid, Exception?> LogUpdateFailedMessage =
        LoggerMessage.Define<Guid>(
            LogLevel.Warning,
            new EventId(5, nameof(LogUpdateFailedMessage)),
            "Update failed for scheme {SchemeId}");

    private static readonly Action<ILogger, Guid, Exception?> LogUpdatedSchemeMessage =
        LoggerMessage.Define<Guid>(
            LogLevel.Information,
            new EventId(6, nameof(LogUpdatedSchemeMessage)),
            "Updated scheme {SchemeId}");

    private static readonly Action<ILogger, Guid, Exception?> LogSchemeHistoryMessage =
        LoggerMessage.Define<Guid>(
            LogLevel.Information,
            new EventId(7, nameof(LogSchemeHistoryMessage)),
            "Displayed scheme family history for {SharedId}");

    // Landing page for the Manage Schemes section (moved from the removed Menu feature) -
    // mirrors legacy Scheme Admin/MenuSchemes.aspx; the left nav (SideNavigationProvider)
    // supplies the actual section contents.
    public IActionResult ManageSchemes() => View();

    // Legacy SchemeList.aspx has no year filter and no search box - Scheme Name search is the separate
    // Search page (Scheme Admin/Search.aspx), reached from Manage Schemes > Search.
    public async Task<IActionResult> Index(int page = 1, int pageSize = PTL.SharedUI.Pagination.PaginationModel.DefaultPageSize, CancellationToken cancellationToken = default) =>
        View(await GetSchemeFamilyListAsync(page, pageSize, cancellationToken));

    // Legacy Scheme Admin/Search.aspx: "Use the search box below to identify the required Scheme by
    // Scheme Name." Nothing is listed until Search is pressed (searched); a blank name then lists every
    // scheme, and each row's View link opens that scheme.
    [HttpGet]
    public async Task<IActionResult> Search(string? schemeName = null, bool searched = false, CancellationToken cancellationToken = default)
    {
        if (schemeName is { Length: > SchemeSearchViewModel.SchemeNameMaxLength })
        {
            ModelState.AddModelError(nameof(schemeName), $"Scheme Name must be {SchemeSearchViewModel.SchemeNameMaxLength} characters or fewer");
            return View(new SchemeSearchViewModel(schemeName, null));
        }

        var results = searched
            ? await searchApiClient.SearchSchemesByNameAsync(new SchemeNameSearchCriteriaRequest(schemeName), cancellationToken)
            : null;

        return View(new SchemeSearchViewModel(schemeName, results));
    }

    // Legacy SchemeListForPrinting.aspx: the same spgaSchemeInfo family list as the main Scheme
    // List, but with no Search box, no Year filter, and no History column - just Identifier, Name,
    // and a View link per year that opens that scheme's printable worksheet.
    public async Task<IActionResult> PrintableSchemes(int page = 1, int pageSize = PTL.SharedUI.Pagination.PaginationModel.DefaultPageSize, CancellationToken cancellationToken = default) =>
        View(await GetSchemeFamilyListAsync(page, pageSize, cancellationToken));

    private async Task<SchemeListViewModel> GetSchemeFamilyListAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        var result = await schemeApiClient.GetSchemeFamiliesAsync(page, pageSize, searchTerm: null, cancellationToken);
        LogDisplayedSchemeListMessage(logger, 0, null, result.Page, result.TotalCount, null);

        return new SchemeListViewModel(result.Page, result.PageSize, result.TotalCount, result.Items);
    }

    // Legacy PrintableScheme.aspx: a standalone worksheet (no site chrome) built from the same
    // spgSchemeBySchemeId fetch as Details/Edit, with a browser-native Print button.
    public async Task<IActionResult> PrintableScheme(Guid schemeId, CancellationToken cancellationToken)
    {
        var scheme = await schemeApiClient.GetSchemeAsync(schemeId, cancellationToken);
        if (scheme is null)
        {
            LogSchemeNotFoundMessage(logger, schemeId, null);
            return NotFound();
        }

        return View(PrintableSchemeWorksheetBuilder.Build(scheme));
    }

    public async Task<IActionResult> Details(Guid id, CancellationToken cancellationToken)
    {
        var scheme = await schemeApiClient.GetSchemeAsync(id, cancellationToken);
        if (scheme is null)
        {
            LogSchemeNotFoundMessage(logger, id, null);
            return NotFound();
        }

        var model = ToFormViewModel(scheme);
        model.IsViewMode = true;
        // View mode renders the instructions as HTML; rows saved by legacy were never sanitised (ITHC-001).
        model.Instructions = SchemeInstructions.Sanitise(model.Instructions);
        await PopulateFormAsync(model, cancellationToken);
        return View(model);
    }

    public async Task<IActionResult> History(Guid sharedId, CancellationToken cancellationToken)
    {
        var history = await schemeApiClient.GetSchemeHistoryAsync(sharedId, cancellationToken);
        var years = await lookupApiClient.GetAllYearsAsync(cancellationToken);
        var yearLabels = years.ToDictionary(y => y.YearId, y => y.Year);

        var rows = history
            .Select(scheme => new SchemeHistoryRowViewModel(
                scheme.SchemeId,
                yearLabels.GetValueOrDefault(scheme.YearId, scheme.YearId.ToString(CultureInfo.InvariantCulture)),
                scheme.Identifier,
                scheme.Name))
            .ToList();

        LogSchemeHistoryMessage(logger, sharedId, null);
        return View(rows);
    }

    // The Scheme List's Next Year column offers Renew against the most recent scheme when next
    // year's does not exist yet (legacy Scheme.aspx?SchemeId=..&renewal=true -> Scheme.RenewScheme).
    // Reuses the Create view and its POST action - the draft is only persisted when the user Saves.
    [HttpGet]
    public async Task<IActionResult> Renew(Guid schemeId, CancellationToken cancellationToken)
    {
        var renewed = await schemeApiClient.RenewSchemeAsync(schemeId, cancellationToken);
        if (renewed is null)
        {
            LogSchemeNotFoundMessage(logger, schemeId, null);
            return NotFound();
        }

        var model = ToFormViewModel(renewed);

        // The draft is not yet saved - SchemeId must be null so the form posts to Create (which
        // server-generates it), while SharedId is preserved so the saved scheme joins the
        // existing family instead of starting a new one.
        model.SchemeId = null;

        await PopulateFormAsync(model, cancellationToken);
        return View("Create", model);
    }

    // Legacy has two separate entry points into Scheme.aspx, and the year is never chosen on the
    // form itself (SetYearTextBox is called on every path; SetYearDropDown is dead code):
    //   Web.sitemap "Create Scheme for Next Year" -> Scheme.aspx                 -> NewScheme(NextYearId)
    //   SchemeList's "Create Scheme for Current Year" -> Scheme.aspx?currentyear=true -> NewScheme(CurrentYearId)
    [HttpGet]
    public Task<IActionResult> Create(CancellationToken cancellationToken) =>
        CreateForYearAsync(currentYear: false, cancellationToken);

    // Every Test, Result Item, Category and Tabulation posts several fields, so a large scheme exceeds the 1,024-value
    // default; Edit and Apply carry the same limit.
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestFormLimits(ValueCountLimit = 20000)]
    public async Task<IActionResult> Create(
        SchemeFormViewModel model,
        string? testCommand = null,
        Guid? selectedItemTypeId = null,
        string? confirmation = null,
        string? command = null,
        CancellationToken cancellationToken = default)
    {
        if (ConfirmRemoval(testCommand, confirmation) is { } confirmationPage)
        {
            return confirmationPage;
        }

        if (await TryHandleTestCommandAsync(model, testCommand, selectedItemTypeId, confirmation, cancellationToken))
        {
            return View(model);
        }

        ValidatePriceText(model);
        if (!ModelState.IsValid)
        {
            model.Instructions = SchemeInstructions.Sanitise(model.Instructions);
            await PopulateFormAsync(model, cancellationToken);
            return View(model);
        }

        var result = await schemeApiClient.CreateSchemeAsync(ToRequest(model), cancellationToken);
        if (!result.Success)
        {
            LogCreateFailedMessage(logger, null);
            AddErrors(result.FieldErrors);
            model.Instructions = SchemeInstructions.Sanitise(model.Instructions);
            await PopulateFormAsync(model, cancellationToken);
            return View(model);
        }

        if (result.Scheme is null)
        {
            LogCreateFailedMessage(logger, null);
            ModelState.AddModelError(string.Empty, "The scheme could not be created.");
            await PopulateFormAsync(model, cancellationToken);
            return View(model);
        }

        LogCreatedSchemeMessage(logger, result.Scheme.SchemeId, null);
        TempData.SetNotification(NotificationType.Success, "Scheme created successfully.");

        // Legacy Apply saves and stays on the scheme. The scheme now exists, so staying means its
        // Edit page - redisplaying Create would insert a second scheme on the next Apply.
        return IsApply(command)
            ? RedirectToAction(nameof(Edit), new { id = result.Scheme.SchemeId })
            : RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public Task<IActionResult> CreateForCurrentYear(CancellationToken cancellationToken) =>
        CreateForYearAsync(currentYear: true, cancellationToken);

    private async Task<IActionResult> CreateForYearAsync(bool currentYear, CancellationToken cancellationToken)
    {
        var settingsTask = lookupApiClient.GetSystemSettingsAsync(cancellationToken);
        var yearsTask = lookupApiClient.GetCurrentYearsAsync(cancellationToken);
        await Task.WhenAll(settingsTask, yearsTask);
        var settings = await settingsTask;
        var years = await yearsTask;

        // GetCurrentYearsAsync returns the current year followed by the next one, so it stands in
        // for the system settings year ids when those are not configured.
        var defaultYearId = currentYear
            ? ResolveYearId(settings.CurrentYearId, years, useFirst: true)
            : ResolveYearId(settings.NextYearId, years, useFirst: false);

        var model = new SchemeFormViewModel
        {
            RequiresAssessment = false,
            YearId = defaultYearId > 0 ? defaultYearId : null,
        };

        // An existing scheme carries its month locks on SchemeResponse.CanEdit; a new one has to
        // ask for them (legacy Scheme.NewScheme runs SetEditPermissions for the same reason).
        if (model.YearId is { } yearId)
        {
            ApplyMonthEditability(model, await lookupApiClient.GetSchemeMonthEditabilityAsync(yearId, cancellationToken));
        }

        await PopulateFormAsync(model, cancellationToken);
        return View("Create", model);
    }

    // Single-level conditions only, deliberately: configuredYearId wins when set, otherwise the
    // first (current year) or last (next year) entry of the current-years list, otherwise 0.
    private static int ResolveYearId(int configuredYearId, IReadOnlyList<YearResponse> years, bool useFirst)
    {
        if (configuredYearId > 0)
        {
            return configuredYearId;
        }

        if (years.Count == 0)
        {
            return 0;
        }

        return useFirst ? years[0].YearId : years[^1].YearId;
    }

    private static void ApplyMonthEditability(SchemeFormViewModel model, SchemeMonthEditabilityResponse editability)
    {
        model.CanEditJan = editability.Jan;
        model.CanEditFeb = editability.Feb;
        model.CanEditMar = editability.Mar;
        model.CanEditApr = editability.Apr;
        model.CanEditMay = editability.May;
        model.CanEditJun = editability.Jun;
        model.CanEditJul = editability.Jul;
        model.CanEditAug = editability.Aug;
        model.CanEditSep = editability.Sep;
        model.CanEditOct = editability.Oct;
        model.CanEditNov = editability.Nov;
        model.CanEditDec = editability.Dec;
    }

    [HttpGet]
    public async Task<IActionResult> Edit(Guid id, CancellationToken cancellationToken)
    {
        var scheme = await schemeApiClient.GetSchemeAsync(id, cancellationToken);
        if (scheme is null)
        {
            return NotFound();
        }

        var model = ToFormViewModel(scheme);
        await PopulateFormAsync(model, cancellationToken);

        // A Previous Year scheme is never offered as a fully editable form, even by typing the Edit URL.
        return scheme.IsReadOnly ? View(PreviousYearView, model) : View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestFormLimits(ValueCountLimit = 20000)]
    public async Task<IActionResult> Edit(
        Guid id,
        SchemeFormViewModel model,
        string? testCommand = null,
        Guid? selectedItemTypeId = null,
        string? confirmation = null,
        string? command = null,
        CancellationToken cancellationToken = default)
    {
        if (ConfirmRemoval(testCommand, confirmation) is { } confirmationPage)
        {
            return confirmationPage;
        }

        if (await TryHandleTestCommandAsync(model, testCommand, selectedItemTypeId, confirmation, cancellationToken))
        {
            return View(model);
        }

        ValidatePriceText(model);
        if (!ModelState.IsValid)
        {
            return await RedisplayEditAsync(model, formView: null, cancellationToken);
        }

        // Legacy ButtonApply_Click saves and stays on the scheme; ButtonSave_Click leaves for the Scheme List.
        return await SaveEditAsync(
            id,
            model,
            formView: null,
            () => IsApply(command) ? RedirectToAction(nameof(Edit), new { id }) : RedirectToAction(nameof(Index)),
            cancellationToken);
    }

    // Legacy's Apply button on a Previous Year scheme: saves what that page leaves editable and stays on the
    // page, where Save would return to the list. The form posts the whole scheme, like Edit, but only the
    // fields legacy leaves editable are taken from it (SchemePreviousYearEdit), so nothing locked can change.
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestFormLimits(ValueCountLimit = 20000)]
    public async Task<IActionResult> Apply(
        Guid id,
        SchemeFormViewModel model,
        string? testCommand = null,
        Guid? selectedItemTypeId = null,
        string? confirmation = null,
        CancellationToken cancellationToken = default)
    {
        model.IsReadOnly = true;

        if (ConfirmRemoval(testCommand, confirmation) is { } confirmationPage)
        {
            return confirmationPage;
        }

        if (await TryHandleTestCommandAsync(model, testCommand, selectedItemTypeId, confirmation, cancellationToken, closedYear: true))
        {
            return View(PreviousYearView, model);
        }

        if (!ModelState.IsValid)
        {
            return await RedisplayEditAsync(model, PreviousYearView, cancellationToken);
        }

        return await SaveEditAsync(id, model, PreviousYearView, () => RedirectToAction(nameof(Edit), new { id }), cancellationToken);
    }

    // Sends an edit to the API and decides what comes next. Edit and Apply differ only in the form they
    // redisplay (null is the action's own view) and where a successful save goes.
    private async Task<IActionResult> SaveEditAsync(Guid id, SchemeFormViewModel model, string? formView, Func<IActionResult> saved, CancellationToken cancellationToken)
    {
        var result = await schemeApiClient.UpdateSchemeAsync(id, ToRequest(model), cancellationToken);

        // Legacy diverted a save that changes an audited Test or Tabulation through Audit.aspx for a reason.
        if (result.AuditReasonRequired)
        {
            return AuditReasonView(result.AuditObjectName, null);
        }

        if (!result.Success)
        {
            LogUpdateFailedMessage(logger, id, null);
            AddErrors(result.FieldErrors);
            return await RedisplayEditAsync(model, formView, cancellationToken);
        }

        LogUpdatedSchemeMessage(logger, id, null);
        TempData.SetNotification(NotificationType.Success, "Scheme updated successfully.");
        return saved();
    }

    private async Task<IActionResult> RedisplayEditAsync(SchemeFormViewModel model, string? formView, CancellationToken cancellationToken)
    {
        // Only the reason is wrong on the audit step: stay there rather than redisplay the whole form.
        if (model.IsAuditStep && OnlyAuditWhyHasErrors())
        {
            return AuditReasonView(model.AuditObjectName, model.AuditWhy);
        }

        model.IsAuditStep = false;
        model.Instructions = SchemeInstructions.Sanitise(model.Instructions);
        await PopulateFormAsync(model, cancellationToken);
        return View(formView, model);
    }

    private bool OnlyAuditWhyHasErrors() =>
        ModelState.Where(entry => entry.Value!.Errors.Count > 0).All(entry => entry.Key == nameof(SchemeFormViewModel.AuditWhy));

    // Legacy Audit.aspx Cancel returned to the Scheme List without saving, which is also where Edit's Cancel goes.
    private ViewResult AuditReasonView(string? auditObjectName, string? auditWhy) =>
        this.AuditReasonPage(new AuditReasonPageViewModel
        {
            AuditObjectName = auditObjectName ?? string.Empty,
            AuditWhy = auditWhy,
            CancelUrl = Url.Action(nameof(Index)) ?? string.Empty,
        });

    // Removing a Test or Category asks first; Confirm and Cancel both post the unsaved form back, so a
    // declined removal redisplays the form exactly as it was.
    private ViewResult? ConfirmRemoval(string? testCommand, string? confirmation)
    {
        if (ConfirmationFlow.IsConfirmed(confirmation) || ConfirmationFlow.IsCancelled(confirmation) || testCommand is null)
        {
            return null;
        }

        string title;
        string message;
        if (testCommand.StartsWith("remove-test:", StringComparison.Ordinal))
        {
            (title, message) = ("Remove Test", "Are you sure you want to remove this Test?");
        }
        else if (testCommand.StartsWith("remove-category:", StringComparison.Ordinal))
        {
            (title, message) = ("Remove Category", "Are you sure you want to remove this Category?");
        }
        else
        {
            return null;
        }

        return this.ConfirmationPage(new ConfirmationPageViewModel
        {
            Title = title,
            Message = message,
            ConfirmText = "Remove",
            IsDestructive = true,
        });
    }

    // Tests tab Add/Remove/Up/Down: mutate the staged tree and re-render without saving or
    // validating, mirroring legacy's ViewState-only behaviour. ModelState is cleared so the
    // re-rendered tree reflects the mutated model rather than the posted values.
    // The Tests tab always posts its hidden picker field, empty unless an Add button filled it,
    // so it has to be nullable or every Save fails to bind it.
    private async Task<bool> TryHandleTestCommandAsync(
        SchemeFormViewModel model,
        string? testCommand,
        Guid? selectedItemTypeId,
        string? confirmation,
        CancellationToken cancellationToken,
        bool closedYear = false)
    {
        var declined = ConfirmationFlow.IsCancelled(confirmation);
        if (!declined && string.IsNullOrWhiteSpace(testCommand))
        {
            return false;
        }

        if (!declined)
        {
            var typeId = selectedItemTypeId ?? PickedItemTypeId(testCommand!) ?? Guid.Empty;
            if (closedYear)
            {
                SchemeTestCommands.TryApplyClosedYear(model, testCommand, typeId);
            }
            else
            {
                SchemeTestCommands.TryApply(model, testCommand!, typeId);
            }
        }

        ModelState.Clear();
        model.Instructions = SchemeInstructions.Sanitise(model.Instructions);
        await PopulateFormAsync(model, cancellationToken);
        return true;
    }

    // Each Add dropdown posts as pick:{command}, so the item type needs no script to reach the server.
    private Guid? PickedItemTypeId(string testCommand) =>
        HttpContext?.Request is { HasFormContentType: true } request
        && request.Form.TryGetValue($"pick:{testCommand}", out var picked)
        && Guid.TryParse(picked.ToString(), out var itemTypeId)
            ? itemTypeId
            : null;

    // Every GET and every failed POST must repopulate the Details tab's option lists and the
    // currency pricing grid before re-rendering, or the dropdowns come back empty.
    private async Task PopulateFormAsync(SchemeFormViewModel model, CancellationToken cancellationToken)
    {
        // Each step fills its own properties of the model, so the lookups can run side by side.
        await Task.WhenAll(
            PopulateYearLabelAsync(model, cancellationToken),
            PopulatePostageOptionsAsync(model, cancellationToken),
            PopulateScheduleOptionsAsync(model, cancellationToken),
            PopulateStartDateAsync(model, cancellationToken),
            PopulatePricesAsync(model, cancellationToken),
            PopulateStaffingOptionsAsync(model, cancellationToken),
            PopulateTestItemTypeOptionsAsync(model, cancellationToken));
    }

    private async Task PopulateScheduleOptionsAsync(SchemeFormViewModel model, CancellationToken cancellationToken)
    {
        var schedulesTask = lookupApiClient.GetSchedulesAsync(cancellationToken);
        var scheduleCodesTask = lookupApiClient.GetScheduleCodesAsync(cancellationToken);
        var daysTask = lookupApiClient.GetDaysAsync(cancellationToken);
        await Task.WhenAll(schedulesTask, scheduleCodesTask, daysTask);

        model.ScheduleOptions = (await schedulesTask).Select(s => new SelectListItem(s.Schedule, s.ScheduleId.ToString())).ToList();
        model.ScheduleCodeOptions = (await scheduleCodesTask).Select(s => new SelectListItem(s.ScheduleCode, s.ScheduleCodeId.ToString())).ToList();
        model.DayOfWeekOptions = (await daysTask).Select(d => new SelectListItem(d.Day, d.DayId.ToString())).ToList();
    }

    // Start Date is read-only and derived, never entered - legacy recalculates it whenever the year
    // or a distribution month changes (Scheme.RecalucalateStartDate), so it is recomputed on every
    // render rather than taken from the posted form.
    private async Task PopulateStartDateAsync(SchemeFormViewModel model, CancellationToken cancellationToken)
    {
        var settings = await lookupApiClient.GetSystemSettingsAsync(cancellationToken);
        if (settings.ContractStartDate != default && model.YearId is { } yearId && yearId > 0)
        {
            model.StartDate = SchemeStartDate.Calculate(ToStartDateInput(model, yearId), settings.ContractStartDate);
        }
    }

    private static CoreScheme ToStartDateInput(SchemeFormViewModel model, int yearId) => new()
    {
        YearId = yearId,
        DistributionAsAvailable = model.DistributionAsAvailable,
        DistributionMonthJan = model.DistributionMonthJan,
        DistributionMonthFeb = model.DistributionMonthFeb,
        DistributionMonthMar = model.DistributionMonthMar,
        DistributionMonthApr = model.DistributionMonthApr,
        DistributionMonthMay = model.DistributionMonthMay,
        DistributionMonthJun = model.DistributionMonthJun,
        DistributionMonthJul = model.DistributionMonthJul,
        DistributionMonthAug = model.DistributionMonthAug,
        DistributionMonthSep = model.DistributionMonthSep,
        DistributionMonthOct = model.DistributionMonthOct,
        DistributionMonthNov = model.DistributionMonthNov,
        DistributionMonthDec = model.DistributionMonthDec,
    };

    // Legacy offers a "None" entry on every consultant/assessor dropdown; leaving a required one
    // unset is what triggers the validation message.
    private async Task PopulateStaffingOptionsAsync(SchemeFormViewModel model, CancellationToken cancellationToken)
    {
        var consultantsTask = lookupApiClient.GetTestConsultantsAsync(cancellationToken);
        var assessorsTask = lookupApiClient.GetAssessorsAsync(cancellationToken);
        var viewersTask = lookupApiClient.GetViewersAsync(cancellationToken);
        await Task.WhenAll(consultantsTask, assessorsTask, viewersTask);
        var consultants = await consultantsTask;
        var assessors = await assessorsTask;
        var viewers = await viewersTask;

        // Legacy's Primary Test Consultant dropdown opens on "- Please Select -" (it is required);
        // Deputy and Secondary are optional and open on "None".
        model.PrimaryTestConsultantOptions = WithPlaceholder(consultants.Select(c => new SelectListItem(c.FriendlyName, c.UserId.ToString())), "- Please Select -");
        model.TestConsultantOptions = WithNone(consultants.Select(c => new SelectListItem(c.FriendlyName, c.UserId.ToString())));
        model.AssessorOptions = WithNone(assessors.Select(a => new SelectListItem(a.FriendlyName, a.UserId.ToString())));
        model.ViewerOptions = viewers.Select(v => new SelectListItem(v.Name, v.ViewerId.ToString())).ToList();
    }

    private static List<SelectListItem> WithNone(IEnumerable<SelectListItem> options) =>
        WithPlaceholder(options, "None");

    private static List<SelectListItem> WithPlaceholder(IEnumerable<SelectListItem> options, string placeholder) =>
        [new SelectListItem(placeholder, string.Empty), .. options];

    // The five Tests tab "Add" dropdowns are scoped to the scheme's year, so only item types
    // valid for that year can be added.
    private async Task PopulateTestItemTypeOptionsAsync(SchemeFormViewModel model, CancellationToken cancellationToken)
    {
        var yearId = model.YearId.GetValueOrDefault();
        SchemeItemTypeKind[] kinds =
        [
            SchemeItemTypeKind.TestType,
            SchemeItemTypeKind.TestResultItemType,
            SchemeItemTypeKind.TestMethodItemType,
            SchemeItemTypeKind.CategoryItemType,
            SchemeItemTypeKind.CriterionItemType,
        ];

        var namesByKind = new Dictionary<SchemeItemTypeKind, IReadOnlyDictionary<Guid, string>>();
        var optionsByKind = new Dictionary<SchemeItemTypeKind, List<SelectListItem>>();

        var lookups = kinds.Select(kind => lookupApiClient.GetSchemeItemTypesAsync(kind, yearId, cancellationToken)).ToArray();
        await Task.WhenAll(lookups);

        for (var k = 0; k < kinds.Length; k++)
        {
            var kind = kinds[k];
            var itemTypes = await lookups[k];
            namesByKind[kind] = itemTypes.ToDictionary(t => t.ItemTypeId, t => t.Name);

            // AC: "Given a test type/criterion item is marked No Longer in Use, When a new
            // scheme/test is configured, Then the retired item is not offered for selection but
            // remains visible on existing schemes." namesByKind (above) stays unfiltered so an
            // already-assigned retired type's name still renders correctly on existing schemes;
            // only the Add dropdown's options are filtered. Now applies to all 5 SchemeItemTypeKind
            // values (TestType/744589, CriterionItemType/744593, TestResultItemType/744590,
            // TestMethodItemType/744591) - this was the last of the 5 to need the fix.
            var selectableItemTypes = kind is SchemeItemTypeKind.TestType or SchemeItemTypeKind.CriterionItemType or SchemeItemTypeKind.TestResultItemType or SchemeItemTypeKind.TestMethodItemType
                ? itemTypes.Where(t => !t.NoLongerInUse)
                : itemTypes;
            optionsByKind[kind] = selectableItemTypes.Select(t => new SelectListItem(t.Name, t.ItemTypeId.ToString())).ToList();
        }

        model.TestTypeOptions = optionsByKind[SchemeItemTypeKind.TestType];
        model.ResultItemTypeOptions = optionsByKind[SchemeItemTypeKind.TestResultItemType];
        model.MethodItemTypeOptions = optionsByKind[SchemeItemTypeKind.TestMethodItemType];
        model.CategoryItemTypeOptions = optionsByKind[SchemeItemTypeKind.CategoryItemType];
        model.CriterionItemTypeOptions = optionsByKind[SchemeItemTypeKind.CriterionItemType];

        SchemeTestCommands.ResolveNames(model, namesByKind);
    }

    // Legacy renders one price row per currency, whether or not the scheme already has a
    // tlnkSchemeCurrency row for it - so the full currency list drives the grid and any existing
    // price is merged in on top. A Previous Year scheme's prices are locked and legacy only fetches
    // the rows it has, so there the grid lists just those: a blank, required row could never be filled in.
    private async Task PopulatePricesAsync(SchemeFormViewModel model, CancellationToken cancellationToken)
    {
        var currencies = await lookupApiClient.GetCurrenciesAsync(cancellationToken);
        var postedPrices = model.Prices.ToDictionary(p => p.CurrencyId);

        model.Prices = currencies
            .Where(currency => !model.IsPreviousYear || postedPrices.ContainsKey(currency.CurrencyId))
            .Select(currency =>
            {
                postedPrices.TryGetValue(currency.CurrencyId, out var posted);
                return new SchemeCurrencyPriceViewModel
                {
                    SchemeCurrencyId = posted?.SchemeCurrencyId ?? Guid.Empty,
                    CurrencyId = currency.CurrencyId,
                    CurrencyName = currency.Name,
                    CurrencySymbol = currency.Symbol,
                    Price = posted?.Price,
                };
            })
            .ToList();
    }

    private void AddErrors(IReadOnlyDictionary<string, string[]> fieldErrors) => this.AddFieldErrors(fieldErrors);

    // Legacy ValidatorPriceRegEx accepted whole numbers or exactly two decimals, and its string CompareValidator
    // (> "0") rejected only a bare "0" - so "0.0" is an invalid number while "0.00" is accepted.
    private static readonly System.Text.RegularExpressions.Regex PriceFormat = new(
        @"^(?:[0-9]*\.[0-9]{2}|[0-9]+)$",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private void ValidatePriceText(SchemeFormViewModel model)
    {
        for (var i = 0; i < model.Prices.Count; i++)
        {
            var key = $"Prices[{i}].Price";
            var text = ModelState[key]?.AttemptedValue?.Trim();
            if (string.IsNullOrEmpty(text) || ModelState[key]!.Errors.Count > 0)
            {
                continue;
            }

            if (!PriceFormat.IsMatch(text))
            {
                ModelState.AddModelError(key, SchemeCurrencyPriceViewModel.PriceInvalidNumber);
            }
            else if (text == "0")
            {
                ModelState.AddModelError(key, SchemeCurrencyPriceViewModel.PriceMustBePositive);
            }
        }
    }

    // Legacy shows the year as a read-only textbox on every path - the entry point decides it and
    // the user never picks it (Scheme.aspx.vb SetYearTextBox). All years are searched, not just
    // current/next, so an older scheme being viewed still resolves its name.
    private async Task PopulateYearLabelAsync(SchemeFormViewModel model, CancellationToken cancellationToken)
    {
        if (model.YearId is not { } yearId)
        {
            model.YearLabel = string.Empty;
            return;
        }

        var years = await lookupApiClient.GetAllYearsAsync(cancellationToken);
        model.YearLabel = years.FirstOrDefault(y => y.YearId == yearId)?.Year
            ?? yearId.ToString(CultureInfo.InvariantCulture);
    }

    // Postage plans are year-scoped (DropDownPostage in the legacy form) - reload against the
    // currently selected YearId so the option list matches the year the scheme belongs to.
    private async Task PopulatePostageOptionsAsync(SchemeFormViewModel model, CancellationToken cancellationToken)
    {
        var plans = await lookupApiClient.GetPostagePricingPlansForYearAsync(model.YearId.GetValueOrDefault(), cancellationToken);
        model.PostageOptions = plans.Select(p => new SelectListItem(p.Name, p.PostageId.ToString())).ToList();
    }

    private static SchemeRequest ToRequest(SchemeFormViewModel model) => new(
        model.YearId.GetValueOrDefault(),
        model.Identifier ?? string.Empty,
        model.Name ?? string.Empty,
        model.ScheduleId.GetValueOrDefault(),
        model.ScheduleCodeId.GetValueOrDefault(),
        model.StartDate,
        model.DistributionMonthApr,
        model.DistributionMonthMay,
        model.DistributionMonthJun,
        model.DistributionMonthJul,
        model.DistributionMonthAug,
        model.DistributionMonthSep,
        model.DistributionAsAvailable,
        model.DistributionMonthOct,
        model.DistributionMonthNov,
        model.DistributionMonthDec,
        model.DistributionMonthJan,
        model.DistributionMonthFeb,
        model.DistributionMonthMar,
        model.WeekNumber.GetValueOrDefault(),
        model.DayOfWeekId.GetValueOrDefault(),
        model.NumberOfSamples.GetValueOrDefault(),
        model.SampleOrigin ?? string.Empty,
        model.Deadline.GetValueOrDefault(),
        model.Subcontractor ?? string.Empty,
        model.CombinedPackaging,
        model.Postage,
        model.CustomsVolume,
        model.SamplePackingInstructions ?? string.Empty,
        model.RequiresAssessment,
        model.CommentsRequired,
        model.Pilot,
        model.LimitedSampleAvailability,
        model.Accredited,
        model.NoVLALabs,
        model.ComerciallyAvailable,
        model.CustomsDescription,
        model.DataConsentDeclarationActive,
        model.DataConsentDeclarationText,
        model.Instructions ?? string.Empty,
        model.DateOfReceipt,
        model.StorageConditions,
        model.ConditionOnReceipt,
        model.TestConsultant1,
        model.TestConsultant2,
        model.TestConsultant3,
        model.TestConsultantTabulationId,
        model.UseExternalReference,
        model.StoreRatings,
        model.Assessor1,
        model.Assessor2,
        model.Assessor3,
        model.Assessor4,
        model.StandardTabulationText,
        model.Prices
            .Where(p => p.Price.HasValue)
            .Select(p => new SchemeCurrencyPriceRequest(p.SchemeCurrencyId, p.CurrencyId, p.Price!.Value))
            .ToList(),
        model.ViewerIds,
        model.Tests
            .Select(t => new SchemeTestRequest(
                t.TestId,
                t.TestTypeId,
                [.. t.ResultItems.Select(i => new SchemeTestItemRequest(i.ItemId, i.ItemTypeId))],
                [.. t.MethodItems.Select(i => new SchemeTestItemRequest(i.ItemId, i.ItemTypeId))],
                [.. t.Categories.Select(c => new SchemeCategoryItemRequest(
                    c.CategoryItemId,
                    c.CategoryItemTypeId,
                    [.. c.Criteria.Select(cr => new SchemeTestItemRequest(cr.ItemId, cr.ItemTypeId))]))]))
            .ToList(),
        model.Tabulations
            .Select(t => new SchemeTabulationRequest(
                t.TabulationId,
                t.Name,
                t.IntendedResultsOnly,
                t.SingleParticipantTabulation,
                t.ShowRatings,
                t.Availability is SchemeTabulationAvailability.All or SchemeTabulationAvailability.ParticipantsOnly,
                t.Availability is SchemeTabulationAvailability.All or SchemeTabulationAvailability.ViewersAndTestConsultantsOnly,
                t.ResultItemIds,
                t.MethodItemIds))
            .ToList(),
        model.SharedId,
        model.AuditWhy);

    private static SchemeFormViewModel ToFormViewModel(SchemeResponse scheme) => new()
    {
        SchemeId = scheme.SchemeId,
        SharedId = scheme.SharedId,
        IsReadOnly = scheme.IsReadOnly,
        LastModified = scheme.LastModified,
        SampleNoSequence = scheme.SampleNoSequence,
        YearId = scheme.YearId,
        Identifier = scheme.Identifier,
        Name = scheme.Name,
        ScheduleId = scheme.ScheduleId,
        ScheduleCodeId = scheme.ScheduleCodeId,
        StartDate = scheme.StartDate,
        DistributionMonthApr = scheme.DistributionMonthApr,
        DistributionMonthMay = scheme.DistributionMonthMay,
        DistributionMonthJun = scheme.DistributionMonthJun,
        DistributionMonthJul = scheme.DistributionMonthJul,
        DistributionMonthAug = scheme.DistributionMonthAug,
        DistributionMonthSep = scheme.DistributionMonthSep,
        DistributionAsAvailable = scheme.DistributionAsAvailable,
        DistributionMonthOct = scheme.DistributionMonthOct,
        DistributionMonthNov = scheme.DistributionMonthNov,
        DistributionMonthDec = scheme.DistributionMonthDec,
        DistributionMonthJan = scheme.DistributionMonthJan,
        DistributionMonthFeb = scheme.DistributionMonthFeb,
        DistributionMonthMar = scheme.DistributionMonthMar,
        WeekNumber = scheme.WeekNumber,
        DayOfWeekId = scheme.DayOfWeekId,
        NumberOfSamples = scheme.NumberOfSamples,
        SampleOrigin = scheme.SampleOrigin,
        Deadline = scheme.Deadline,
        Subcontractor = scheme.Subcontractor,
        CombinedPackaging = scheme.CombinedPackaging,
        Postage = scheme.Postage,
        CustomsVolume = scheme.CustomsVolume,
        SamplePackingInstructions = scheme.SamplePackingInstructions,
        RequiresAssessment = scheme.RequiresAssessment,
        CommentsRequired = scheme.CommentsRequired,
        Pilot = scheme.Pilot,
        LimitedSampleAvailability = scheme.LimitedSampleAvailability,
        Accredited = scheme.Accredited,
        NoVLALabs = scheme.NoVLALabs,
        ComerciallyAvailable = scheme.ComerciallyAvailable,
        CustomsDescription = scheme.CustomsDescription,
        DataConsentDeclarationActive = scheme.DataConsentDeclarationActive,
        DataConsentDeclarationText = scheme.DataConsentDeclarationText,
        Instructions = scheme.Instructions,
        DateOfReceipt = scheme.DateOfReceipt,
        StorageConditions = scheme.StorageConditions,
        ConditionOnReceipt = scheme.ConditionOnReceipt,
        TestConsultant1 = scheme.TestConsultant1,
        TestConsultant2 = scheme.TestConsultant2,
        TestConsultant3 = scheme.TestConsultant3,
        TestConsultantTabulationId = scheme.TestConsultantTabulationId,
        UseExternalReference = scheme.UseExternalReference,
        StoreRatings = scheme.StoreRatings,
        Assessor1 = scheme.Assessor1,
        Assessor2 = scheme.Assessor2,
        Assessor3 = scheme.Assessor3,
        Assessor4 = scheme.Assessor4,
        StandardTabulationText = scheme.StandardTabulationText,
        CanEditJan = scheme.CanEdit?.Jan ?? true,
        CanEditFeb = scheme.CanEdit?.Feb ?? true,
        CanEditMar = scheme.CanEdit?.Mar ?? true,
        CanEditApr = scheme.CanEdit?.Apr ?? true,
        CanEditMay = scheme.CanEdit?.May ?? true,
        CanEditJun = scheme.CanEdit?.Jun ?? true,
        CanEditJul = scheme.CanEdit?.Jul ?? true,
        CanEditAug = scheme.CanEdit?.Aug ?? true,
        CanEditSep = scheme.CanEdit?.Sep ?? true,
        CanEditOct = scheme.CanEdit?.Oct ?? true,
        CanEditNov = scheme.CanEdit?.Nov ?? true,
        CanEditDec = scheme.CanEdit?.Dec ?? true,
        Prices = (scheme.Prices ?? [])
            .Select(p => new SchemeCurrencyPriceViewModel
            {
                SchemeCurrencyId = p.SchemeCurrencyId,
                CurrencyId = p.CurrencyId,
                CurrencyName = p.CurrencyName,
                CurrencySymbol = p.CurrencySymbol,
                Price = p.Price,
            })
            .ToList(),
        ViewerIds = (scheme.ViewerIds ?? []).ToList(),
        Tests = (scheme.Tests ?? [])
            .Select(t => new SchemeTestViewModel
            {
                TestId = t.TestId,
                TestTypeId = t.TestTypeId,
                TestType = t.TestType,
                ResultItems = [.. t.ResultItems.Select(i => new SchemeTestItemViewModel { ItemId = i.ItemId, ItemTypeId = i.ItemTypeId, Name = i.Name })],
                MethodItems = [.. t.MethodItems.Select(i => new SchemeTestItemViewModel { ItemId = i.ItemId, ItemTypeId = i.ItemTypeId, Name = i.Name })],
                Categories = [.. t.Categories.Select(c => new SchemeCategoryItemViewModel
                {
                    CategoryItemId = c.CategoryItemId,
                    CategoryItemTypeId = c.CategoryItemTypeId,
                    Name = c.Name,
                    Criteria = [.. c.Criteria.Select(cr => new SchemeTestItemViewModel { ItemId = cr.ItemId, ItemTypeId = cr.ItemTypeId, Name = cr.Name })],
                })],
            })
            .ToList(),
        Tabulations = (scheme.Tabulations ?? [])
            .Select(t => new SchemeTabulationViewModel
            {
                TabulationId = t.TabulationId,
                Name = t.Name,
                IntendedResultsOnly = t.IntendedResultsOnly,
                SingleParticipantTabulation = t.SingleParticipantTabulation,
                ShowRatings = t.ShowRatings,
                Availability = ToAvailability(t.AvailableToParticipants, t.AvailableToViewers),
                ResultItemIds = [.. t.ResultItemIds],
                MethodItemIds = [.. t.MethodItemIds],
            })
            .ToList()
    };

    private static SchemeTabulationAvailability ToAvailability(bool availableToParticipants, bool availableToViewers) =>
        (availableToParticipants, availableToViewers) switch
        {
            (true, true) => SchemeTabulationAvailability.All,
            (true, false) => SchemeTabulationAvailability.ParticipantsOnly,
            _ => SchemeTabulationAvailability.ViewersAndTestConsultantsOnly,
        };
}
