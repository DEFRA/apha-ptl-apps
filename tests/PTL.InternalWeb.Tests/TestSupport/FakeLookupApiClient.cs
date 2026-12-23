using PTL.ApiClient;
using PTL.Contracts.Lookup;

namespace PTL.InternalWeb.Tests.TestSupport;

// Test double for ILookupApiClient so CustomerController tests don't need a real HTTP call
// to PTL.Api. Returns empty lists by default (SelectListItem population is not the concern
// of these tests).
internal sealed class FakeLookupApiClient : ILookupApiClient
{
    public IReadOnlyList<CountryResponse> Countries { get; set; } = [];
    public IReadOnlyList<CurrencyResponse> Currencies { get; set; } = [];
    public IReadOnlyList<CustomerTypeResponse> CustomerTypes { get; set; } = [];
    public IReadOnlyList<VatRatingResponse> VatRatings { get; set; } = [];
    public IReadOnlyList<LabTypeResponse> LabTypes { get; set; } = [];
    public IReadOnlyList<YearResponse> Years { get; set; } = [];
    public IReadOnlyList<YearResponse> AllYears { get; set; } = [];
    public IReadOnlyList<YearResponse> WeightedPricingYears { get; set; } = [];
    public IReadOnlyList<SchemeCurrencyResponse> SchemeCurrencies { get; set; } = [];
    public IReadOnlyList<PostagePricingPlanResponse> PostagePricingPlans { get; set; } = [];
    public SystemSettingsResponse SystemSettings { get; set; } = new(string.Empty, new DateTime(2025, 4, 1));
    public IReadOnlyList<GroupAddressResponse> GroupAddresses { get; set; } = [];

    // Set CallDelay to hold the Scheme form's lookups open so MaxInFlight shows how many ran at once.
    public TimeSpan CallDelay { get; set; }
    public int MaxInFlight { get; private set; }
    private int _inFlight;

    private async Task<T> Tracked<T>(T value)
    {
        if (CallDelay <= TimeSpan.Zero)
        {
            return value;
        }

        var now = Interlocked.Increment(ref _inFlight);
        lock (this)
        {
            MaxInFlight = Math.Max(MaxInFlight, now);
        }

        await Task.Delay(CallDelay);
        Interlocked.Decrement(ref _inFlight);
        return value;
    }

    public Task<IReadOnlyList<CountryResponse>> GetCountriesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Countries);

    public Task<IReadOnlyList<CurrencyResponse>> GetCurrenciesAsync(CancellationToken cancellationToken = default) =>
        Tracked(Currencies);

    public Task<IReadOnlyList<CustomerTypeResponse>> GetCustomerTypesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(CustomerTypes);

    public Task<IReadOnlyList<VatRatingResponse>> GetVatRatingsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(VatRatings);

    public Task<IReadOnlyList<LabTypeResponse>> GetLabTypesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(LabTypes);

    public Task<IReadOnlyList<YearResponse>> GetCurrentYearsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Years);

    public Task<IReadOnlyList<YearResponse>> GetAllYearsAsync(CancellationToken cancellationToken = default) =>
        Tracked(AllYears);

    public Task<IReadOnlyList<YearResponse>> GetWeightedPricingYearsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(WeightedPricingYears);

    public Task<IReadOnlyList<SchemeCurrencyResponse>> GetSchemeCurrenciesAsync(Guid schemeId, CancellationToken cancellationToken = default) =>
        Task.FromResult(SchemeCurrencies);

    public Task<IReadOnlyList<PostagePricingPlanResponse>> GetPostagePricingPlansForYearAsync(int yearId, CancellationToken cancellationToken = default) =>
        Tracked(PostagePricingPlans);

    public Task<SystemSettingsResponse> GetSystemSettingsAsync(CancellationToken cancellationToken = default) =>
        Tracked(SystemSettings);

    public Task<IReadOnlyList<GroupAddressResponse>> GetGroupAddressesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(GroupAddresses);

    public IReadOnlyList<ScheduleResponse> Schedules { get; set; } = [];
    public IReadOnlyList<ScheduleCodeResponse> ScheduleCodes { get; set; } = [];
    public IReadOnlyList<DayResponse> Days { get; set; } = [];
    public PTL.Contracts.Scheme.SchemeMonthEditabilityResponse SchemeMonthEditability { get; set; } =
        new(true, true, true, true, true, true, true, true, true, true, true, true);

    public Task<PTL.Contracts.Scheme.SchemeMonthEditabilityResponse> GetSchemeMonthEditabilityAsync(int yearId, CancellationToken cancellationToken = default) =>
        Task.FromResult(SchemeMonthEditability);

    public Task<IReadOnlyList<ScheduleResponse>> GetSchedulesAsync(CancellationToken cancellationToken = default) =>
        Tracked(Schedules);

    public Task<IReadOnlyList<ScheduleCodeResponse>> GetScheduleCodesAsync(CancellationToken cancellationToken = default) =>
        Tracked(ScheduleCodes);

    public Task<IReadOnlyList<DayResponse>> GetDaysAsync(CancellationToken cancellationToken = default) =>
        Tracked(Days);

    public IReadOnlyList<SchemeUserResponse> TestConsultants { get; set; } = [];
    public IReadOnlyList<SchemeUserResponse> Assessors { get; set; } = [];
    public IReadOnlyList<PTL.Contracts.Participant.ViewerResponse> Viewers { get; set; } = [];

    public Task<IReadOnlyList<SchemeUserResponse>> GetTestConsultantsAsync(CancellationToken cancellationToken = default) =>
        Tracked(TestConsultants);

    public Task<IReadOnlyList<SchemeUserResponse>> GetAssessorsAsync(CancellationToken cancellationToken = default) =>
        Tracked(Assessors);

    public Task<IReadOnlyList<PTL.Contracts.Participant.ViewerResponse>> GetViewersAsync(CancellationToken cancellationToken = default) =>
        Tracked(Viewers);

    public IReadOnlyList<SchemeItemTypeResponse> SchemeItemTypes { get; set; } = [];

    public Task<IReadOnlyList<SchemeItemTypeResponse>> GetSchemeItemTypesAsync(SchemeItemTypeKind kind, int yearId, CancellationToken cancellationToken = default) =>
        Tracked(SchemeItemTypes);

    public IReadOnlyList<TestReturnValueTypeResponse> TestReturnValueTypes { get; set; } = [];

    public Task<IReadOnlyList<TestReturnValueTypeResponse>> GetTestReturnValueTypesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(TestReturnValueTypes);
}
