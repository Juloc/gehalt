using Gehalt.Engine;

namespace Gehalt.Salary;

/// <summary>The stored profile of a person and the usual pay day. <c>Profile</c> is null while nothing is saved (an empty profile).</summary>
public sealed record ProfileView(CompensationProfileInput? Profile, int? PayDay, DateTimeOffset? UpdatedAt);

/// <summary>One event of the history with the profile in force after it and what it changed against the event before.</summary>
public sealed record HistoryEntryView(
    Guid Id,
    DateOnly EffectiveDate,
    int Sequence,
    string EventType,
    string Title,
    string? Note,
    IReadOnlyList<string> ChangedFields,
    CompensationProfileInput Profile,
    decimal ContractualGrossAnnual,
    decimal EstimatedCashNetAnnual,
    decimal EstimatedCashNetMonthly,
    int RulesTaxYear,
    ProfileHistoryDelta? DeltaFromPrevious,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>One date of the timeline: the figures of the profile in force then, and the change against the first point (nominal, inflation, real).</summary>
public sealed record TimelinePoint(
    DateOnly Date,
    decimal ContractualGrossAnnual,
    decimal EstimatedCashNetAnnual,
    decimal FullWorthValueAnnual,
    decimal EmployerTotalCostAnnual,
    decimal TaxesAnnual,
    decimal SocialInsuranceAnnual,
    decimal GrossIncludingCompanyCarAnnual,
    decimal PurchasingPowerMaintenanceGrossAnnual,
    decimal NominalChangePercent,
    decimal InflationPercent,
    decimal RealChangePercent,
    int RulesTaxYear,
    Guid? SourceEventId,
    string? SourceEventTitle);

/// <param name="InflationSource">Where the price index comes from, and <paramref name="InflationDataAsOf"/> the day its data ends (the real change is only as good as that).</param>
public sealed record TimelineView(DateOnly From, DateOnly To, IReadOnlyList<TimelinePoint> Points, ProfileTimelineSummary? Summary, string InflationSource, string InflationDataAsOf);

/// <summary>One month of a year; <c>Source</c> is "computed" (payslips come in milestone 2).</summary>
public sealed record MonthRow(int Month, decimal Gross, decimal Net, string Source);

/// <summary>The date of the next salary and its regular net; both null when there is no pay day or no profile.</summary>
public sealed record NextSalaryView(DateOnly? Date, decimal? Net, string Source);

public sealed record OtherIncomeRow(
    Guid Id,
    string IncomeType,
    string? Label,
    decimal MonthlyAmount,
    decimal AnnualAmount,
    DateOnly ValidFrom,
    DateOnly? ValidTo,
    bool CountsTowardPersonalIncome,
    string? Note,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>A suggested kind of other income; <c>Key</c> is the text that names it. The stored kind is an open set.</summary>
public sealed record OtherIncomeType(string Type, string Key);
