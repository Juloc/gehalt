namespace Gehalt.Engine;

// Ported from FullWorth PensionProjectionContracts.cs :19-151 (docs/inventory/pension.md section 4).
// Changed: no currency, no missing_rate, no missing currencies (Gehalt is euro only); the input is plain
// facts (rows the service loads), not entities.

/// <summary>
/// The projection half of the pension feature: what a contract might be worth at retirement, and how two
/// of them compare.
///
/// The whole feature exists under one constraint, and it is the reason these types look the way they do:
/// <b>a projection must never be able to pass for a value.</b> Only a stated balance is a fact; this layer
/// computes, and it computes <b>on read only</b>: nothing here writes a row, so a scenario the user tried
/// cannot leak into a stored value later.
///
/// The second constraint is the one that makes a comparison honest. With the same return and the same
/// costs, <c>50 € + 288 €</c> is <c>338 €</c>: splitting a contribution across two contracts produces no
/// extra compound interest, and any comparison that shows an advantage there is lying. So
/// <see cref="BavComparisonResult"/> cannot report a difference without naming which of the real causes
/// produced it — see <see cref="BavDeltaCause"/>.
/// </summary>
public sealed record BavProjectionRequest(
    /// <summary>The contracts to project. Empty means every contract that still holds capital.</summary>
    IReadOnlyList<Guid>? ContractIds = null,
    /// <summary>
    /// Annual return in percent. The UI offers 3 / 5 / 7 and a free field; a projection without a stated
    /// assumption is exactly what this feature must not produce.
    /// </summary>
    decimal ReturnPercent = 5m,
    /// <summary>
    /// Retirement date to project to. Null uses each contract's own retirement date; a contract without
    /// one cannot be projected and says so rather than borrowing somebody else's date.
    /// </summary>
    DateOnly? RetirementDate = null,
    /// <summary>
    /// Whether to keep paying the current contribution until retirement. False projects the balance
    /// alone, which is the honest reading for a <c>paid_up</c> contract.
    /// </summary>
    bool ContinueContributions = true);

/// <summary>
/// One contract's projection. Everything here is an assumption except <see cref="CurrentBalance"/> and
/// <see cref="GuaranteedCapital"/> — and those two are the only figures the user has been promised.
/// </summary>
public sealed record BavContractProjection(
    Guid ContractId,
    string ProviderName,
    /// <summary>Today's balance, from the newest snapshot. A fact, not a projection.</summary>
    decimal? CurrentBalance,
    DateOnly? BalanceAsOf,
    /// <summary>What the document guaranteed, where it guaranteed anything. A fact about the contract.</summary>
    decimal? GuaranteedCapital,
    decimal? GuaranteedMonthlyAnnuity,
    /// <summary>Gehalt's own arithmetic. Always labelled, never stored.</summary>
    decimal? ProjectedCapital,
    /// <summary>
    /// Derived from <see cref="ProjectedCapital"/> and the contract's guaranteed annuity factor. Null
    /// when the contract states no factor — a monthly annuity invented from a capital sum would be the
    /// most misleading number on the screen.
    /// </summary>
    decimal? ProjectedMonthlyAnnuity,
    decimal ReturnPercent,
    int MonthsToRetirement,
    /// <summary>The employee share paid in from today until retirement. What this costs the user.</summary>
    decimal EmployeeContributionsAhead,
    /// <summary>The employer share over the same period. A benefit — never a cost, never spendable.</summary>
    decimal EmployerContributionsAhead,
    /// <summary>
    /// The known costs applied to the projection, and only the known ones. A cost marked estimated is
    /// applied and reported as estimated; a cost the documents never stated is not invented.
    /// </summary>
    decimal CostsApplied,
    bool CostsIncludeEstimates,
    /// <summary>Why this contract could not be projected, when it could not. See <see cref="BavProjectionBlockers"/>.</summary>
    string? Blocker = null);

/// <summary>Why a contract cannot be projected. Each one is a missing fact, never a guess Gehalt makes.</summary>
public static class BavProjectionBlockers
{
    /// <summary>No retirement date on the contract and none supplied by the caller.</summary>
    public const string NoRetirementDate = "no_retirement_date";

    /// <summary>No snapshot at all, so there is no balance to grow.</summary>
    public const string NoBalance = "no_balance";

    /// <summary>The retirement date is in the past: this contract is in or past payout.</summary>
    public const string AlreadyDue = "already_due";
}

/// <summary>
/// The projection over a set of contracts (euro). A contract that cannot be projected is listed in
/// <see cref="Excluded"/> with its blocker and stays out of the totals.
/// </summary>
public sealed record BavProjectionResult(
    decimal ReturnPercent,
    IReadOnlyList<BavContractProjection> Contracts,
    decimal TotalCurrentBalance,
    decimal TotalGuaranteedCapital,
    decimal TotalProjectedCapital,
    decimal TotalGuaranteedMonthlyAnnuity,
    decimal TotalProjectedMonthlyAnnuity,
    /// <summary>Contracts left out of the totals, with the reason. Silence about them would be the bug.</summary>
    IReadOnlyList<BavContractProjection> Excluded);

/// <summary>
/// A comparison of two projections of the same money. <see cref="Cause"/> is not optional decoration:
/// it is what stops the comparison from claiming an advantage that arithmetic cannot produce.
/// </summary>
public sealed record BavComparisonResult(
    BavProjectionResult Left,
    BavProjectionResult Right,
    decimal CapitalDelta,
    decimal AnnuityDelta,
    /// <summary>
    /// Which real difference produced the delta, or <see cref="BavDeltaCause.None"/> when the two are
    /// the same money under the same assumptions and the delta is therefore zero.
    /// </summary>
    IReadOnlyList<string> Cause,
    /// <summary>
    /// True when the two sides carry the same total contribution at the same return and the same costs.
    /// Then the capital delta MUST be zero, and the UI says so in words: splitting a contribution
    /// across contracts produces no extra compound interest.
    /// </summary>
    bool SameMoneySameAssumptions);

/// <summary>
/// The only things that can make two bAV contracts differ for the same money. Anything else in a
/// comparison is an artefact, which is why the result has to name one of these.
/// </summary>
public static class BavDeltaCause
{
    public const string Costs = "costs";
    public const string Guarantee = "guarantee";
    public const string InvestmentConcept = "investment_concept";

    /// <summary>Same money, same assumptions: the delta is zero and there is nothing to attribute.</summary>
    public const string None = "none";

    /// <summary>The two sides assume different returns, so they are not comparable as contracts at all.</summary>
    public const string DifferentAssumptions = "different_assumptions";
}

/// <summary>Why a projection or comparison was refused. Stable codes (CODE-04).</summary>
public static class BavProjectionErrors
{
    /// <summary>The assumed return is outside -100 to 100 percent.</summary>
    public const string InvalidReturn = "invalid_return";

    /// <summary>A requested contract is not among the facts handed in (never answered with a smaller total).</summary>
    public const string NotFound = "not_found";

    /// <summary>The request grows a capital past what a decimal holds (a far retirement date at a high return).</summary>
    public const string OutOfRange = "out_of_range";
}

/// <summary>A projection, or the code of the refusal.</summary>
public sealed record BavProjectionOutcome(BavProjectionResult? Projection = null, string? Error = null);

/// <summary>A comparison, or the code of the refusal.</summary>
public sealed record BavComparisonOutcome(BavComparisonResult? Comparison = null, string? Error = null);

// ---- the facts the engine is handed (plain rows; the service loads them in one batch) ----

/// <summary>Contract states, as stored. <c>paid_up</c> (beitragsfrei) keeps balance and costs but takes no contribution.</summary>
public static class BavContractStatuses
{
    public const string Active = "active";
    public const string PaidUp = "paid_up";
    public const string InPayout = "in_payout";
    public const string Transferred = "transferred";
    public const string Terminated = "terminated";

    /// <summary>A contract that still holds capital and still develops. Beitragsfrei is one of these.</summary>
    public static bool HoldsCapital(string? status) => status is Active or PaidUp or InPayout;
}

/// <summary>How often a contribution is paid. A one-off is an Einmalbeitrag, not a cycle of zero.</summary>
public static class BavContributionCycles
{
    public const string Monthly = "monthly";
    public const string Quarterly = "quarterly";
    public const string SemiAnnual = "semiannual";
    public const string Yearly = "yearly";
    public const string OneOff = "one_off";

    /// <summary>How many payments of this cycle fall in a year. A one-off has none by definition.</summary>
    public static int PaymentsPerYear(string? cycle) => cycle switch
    {
        Monthly => 12,
        Quarterly => 4,
        SemiAnnual => 2,
        Yearly => 1,
        _ => 0
    };
}

/// <summary>The cost vocabulary the projection reads: the aggregate kind, the one basis and the timing it cares about.</summary>
public static class BavCostTerms
{
    /// <summary>Effektivkosten / reduction in yield: an aggregate over the other kinds, never added to them.</summary>
    public const string EffectiveCost = "effective_cost";
    public const string PercentOfCapital = "percent_of_capital";
    public const string Incurred = "incurred";

    public static bool IsAggregate(string? kind) => kind == EffectiveCost;
}

public sealed record BavContractFacts(
    Guid Id,
    string ProviderName,
    string Status,
    DateOnly? RetirementDate,
    /// <summary>Monthly annuity per 10 000 of capital, where the contract states it.</summary>
    decimal? GuaranteedAnnuityFactor,
    DateTimeOffset CreatedAt);

public sealed record BavSnapshotFacts(
    Guid ContractId,
    DateOnly EffectiveDate,
    bool IsCurrent,
    decimal? Balance,
    decimal? GuaranteedCapitalAtRetirement,
    decimal? GuaranteedMonthlyAnnuity,
    DateTimeOffset CreatedAt);

public sealed record BavContributionFacts(
    Guid ContractId,
    DateOnly ValidFrom,
    DateOnly? ValidUntil,
    string Cycle,
    decimal EmployeeAmount,
    decimal EmployerAmount,
    decimal EmployerSubsidyAmount,
    DateTimeOffset CreatedAt);

public sealed record BavCostFacts(
    Guid ContractId,
    string Kind,
    string Basis,
    decimal? Percent,
    string Timing,
    DateOnly EffectiveDate,
    DateOnly? AppliesUntilDate,
    bool ContinuesWhenPaidUp,
    bool IsEstimated,
    DateTimeOffset CreatedAt);

/// <summary>A fund holding, used only to tell two investment concepts apart in a comparison.</summary>
public sealed record BavAllocationFacts(
    Guid ContractId,
    DateOnly EffectiveDate,
    string? Isin,
    string? FundName,
    decimal WeightPercent,
    decimal? OngoingChargesPercent);

/// <summary>Everything the projection reads, for one person, loaded in one batch.</summary>
public sealed record BavFacts(
    IReadOnlyList<BavContractFacts> Contracts,
    IReadOnlyList<BavSnapshotFacts> Snapshots,
    IReadOnlyList<BavContributionFacts> Contributions,
    IReadOnlyList<BavCostFacts> Costs,
    IReadOnlyList<BavAllocationFacts> Allocations);
