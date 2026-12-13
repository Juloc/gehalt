namespace Gehalt.Engine;

public static class ContractKinds
{
    public const string Contract = "contract";
    public const string Addendum = "addendum";
}

/// <summary>A further named field of the contract that the reading found for certain (probation, place, ...).</summary>
public sealed record ContractField(string Label, string Value);

/// <summary>What the reading of a contract or addendum gives: every field may be missing, nothing is invented. Warnings are codes (<c>reading.*</c>).</summary>
public sealed record ContractExtractionResult(
    DateOnly? ValidFrom,
    string? Kind,
    string? Employer,
    decimal? GrossMonthly,
    decimal? WeeklyHours,
    decimal? VacationDays,
    bool? CompanyCar,
    decimal? BavEmployerShare,
    string? NoticePeriod,
    string? Position,
    IReadOnlyList<ContractField> Extras,
    decimal ConfidencePercent,
    IReadOnlyList<string> DetectedLabels,
    IReadOnlyList<string> Warnings);

/// <summary>A confirmed state of the contract: all values that hold from <see cref="ValidFrom"/> on.</summary>
public sealed record ContractStateWrite(
    DateOnly ValidFrom,
    string Kind,
    decimal GrossMonthly,
    string? Employer = null,
    decimal? WeeklyHours = null,
    decimal? VacationDays = null,
    bool CompanyCar = false,
    decimal? BavEmployerShare = null,
    string? NoticePeriod = null,
    string? Position = null,
    IReadOnlyList<ContractField>? Extras = null,
    string? Note = null);

/// <summary>A stored state as the change log takes it (<c>DocumentId</c> is the document it came from, if any).</summary>
public sealed record ContractStateView(Guid Id, ContractStateWrite State, DateTimeOffset ConfirmedAt, Guid? DocumentId);

/// <summary>
/// A value that changed against the state before. There is no text in logic (I18N-01): the field is a key (<c>gross</c>, <c>hours</c>, <c>vacation</c>, <c>car</c>, <c>bav</c>, <c>notice</c>, <c>employer</c>, <c>position</c>, or <c>extra:&lt;label&gt;</c>),
/// the values are raw in invariant form with a unit (<c>money</c>, <c>hours</c>, <c>days</c>, <c>bool</c>, <c>text</c>); <c>Percent</c> only for the gross.
/// </summary>
public sealed record ContractFieldChange(string Key, string Unit, string? Old, string? New, decimal? Percent);

public sealed record ContractFieldValue(string Key, string Unit, string Value);

/// <summary>The title of an event as a structure: the page writes the words (<c>Kind</c> is contract or addendum).</summary>
public sealed record ContractTitle(string Kind, string? Employer, bool IsFirst);

/// <summary>One event of the change log: a state against the confirmed one before. <c>Badge</c> is a code: <c>start</c>, <c>raise</c>, <c>salary_change</c>, <c>worktime</c>, <c>benefits</c>, <c>addendum</c>, <c>change</c>.</summary>
public sealed record ContractEvent(
    Guid Id,
    DateOnly ValidFrom,
    string Kind,
    string Badge,
    ContractTitle Title,
    IReadOnlyList<ContractFieldChange> Changed,
    IReadOnlyList<ContractFieldValue> Unchanged,
    DateTimeOffset ConfirmedAt,
    Guid? DocumentId);

/// <summary>
/// A finding of the check of contract states against payslips. <c>Kind</c> is <c>change_detected</c> (the same other gross for two months or up to the last payslip: <c>SuggestedValidFrom</c> and <c>SuggestedGross</c> say what to add)
/// or <c>differs</c> (one month). <c>Month</c> is the first of the month, <c>Running</c> the payslip's running gross, <c>Contract</c> the gross the contract promises.
/// </summary>
public sealed record ContractHint(string Kind, DateOnly Month, decimal Running, decimal Contract, DateOnly? SuggestedValidFrom, decimal? SuggestedGross);
