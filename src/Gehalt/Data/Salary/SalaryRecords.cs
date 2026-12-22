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
    string? SourceEventTitle,
    bool InflationOutsideIndex);

/// <param name="InflationSource">Where the price index comes from, and <paramref name="InflationDataAsOf"/> the day its data ends (the real change is only as good as that).</param>
/// <param name="InflationOutsideIndex">The span goes beyond the days the price index knows: the inflation and real figures do not cover all of it.</param>
public sealed record TimelineView(DateOnly From, DateOnly To, IReadOnlyList<TimelinePoint> Points, ProfileTimelineSummary? Summary, string InflationSource, string InflationDataAsOf, bool InflationOutsideIndex);

/// <summary>
/// One month of a year; <c>Source</c> is "computed" (payslips come in milestone 2). Gross minus taxes, social insurance, the own occupational pension and other own costs is the net.
/// <c>Change</c> is the direction of the net against the month before (-1, 0 or 1; null when there is none), <c>Why</c> what explains it.
/// </summary>
public sealed record MonthRow(int Month, decimal Gross, decimal Net, string Source, decimal Taxes, decimal SocialInsurance, decimal Pension, decimal Other, int RulesTaxYear,
    int? Change, IReadOnlyList<MonthWhy> Why);

/// <summary>
/// Why a month is what it is. <c>Kind</c>: "event" (one that starts in this month, with its title, day and the change of the gross in per cent), "thirteenth", "fourteenth", "bonus", "oneoff" (with the gross amount),
/// "after_special" (the month before had a special payment), "same", "changed" (different, with no reason known).
/// </summary>
public sealed record MonthWhy(string Kind, decimal? Amount = null, string? Title = null, DateOnly? Date = null, decimal? Percent = null);

/// <summary>The date of the next salary with its regular net and gross; all null when there is no pay day or no profile.</summary>
public sealed record NextSalaryView(DateOnly? Date, decimal? Net, string Source, decimal? Gross = null);

/// <summary>This year of a person, month by month (page Übersicht). The percentages are null while last year is not complete or the price index has no value.</summary>
public sealed record YearOverview(int Year, DateOnly Today, bool HasHistory, IReadOnlyList<MonthRow> Months, NextSalaryView Next, decimal? MoreGrossPercent, decimal? RealPercent,
    string InflationDataAsOf, bool OutsideIndex);

/// <summary>One year of the history: the contractual gross and the net of the profile in force at its end, and that net in the prices of the first year.</summary>
public sealed record CareerYear(int Year, decimal Gross, decimal Net, decimal NetInFirstPrices);

/// <summary>One event with the one before it; <c>PricePercent</c> is the price rise of its year against the year before (null without an index), <c>RealPercent</c> the change of the gross after that rise.</summary>
public sealed record CareerStep(HistoryEntryView Entry, HistoryEntryView? Previous, decimal? PricePercent, decimal? RealPercent);

/// <summary>Since the first event: the change of gross, net, prices and net after prices. Null while the history has no day up to today.</summary>
public sealed record CareerTotals(int FirstYear, decimal GrossPercent, decimal NetPercent, decimal PricePercent, decimal RealPercent);

/// <summary>How the salary developed (page Verlauf). The steps are newest first.</summary>
public sealed record Career(DateOnly Today, bool HasHistory, CareerTotals? Totals, IReadOnlyList<CareerYear> Years, IReadOnlyList<CareerStep> Steps, NextSalaryView Next,
    string InflationDataAsOf, bool OutsideIndex, DateOnly IndexKnownFrom, DateOnly IndexKnownUntil);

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
