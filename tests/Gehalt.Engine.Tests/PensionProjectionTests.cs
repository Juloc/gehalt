namespace Gehalt.Engine.Tests;

/// <summary>
/// The projection arithmetic (docs/inventory/pension.md section 4), ported from FullWorth's
/// PensionProjectionTests.cs. The calculator half: every figure a user is shown here is an assumption, so the
/// arithmetic behind it has to be checkable by hand, and these tests pin the three conventions the numbers rest
/// on: twelfth-root compounding, a contribution at the start of the month, and a cost percentage taken off the
/// return in percentage points. Values are FullWorth's, unchanged.
/// </summary>
public sealed class PensionProjectionCalculatorTests
{
    private static readonly PensionProjectionCalculator Calculator = new();

    /// <summary>
    /// A balance, no contributions, a round return and a whole number of years: 10 000 € at 5 % for two
    /// years is 10 000 · 1.05² and nothing else. If this drifts, everything below it is guesswork.
    /// </summary>
    [Fact]
    public void A_round_return_over_whole_years_lands_on_the_cent()
    {
        Assert.Equal(11_025.00m, Cents(Calculator.Project(10_000m, 0m, 24, 5m, 0m)));
        Assert.Equal(10_500.00m, Cents(Calculator.Project(10_000m, 0m, 12, 5m, 0m)));
        Assert.Equal(11_576.25m, Cents(Calculator.Project(10_000m, 0m, 36, 5m, 0m)));
    }

    /// <summary>
    /// The decision this whole file exists for. Twelve months of monthly compounding must reproduce the
    /// annual assumption exactly: 7 % a year is 7 % after twelve months. The <c>annual / 12</c>
    /// shortcut instead produces 7.229 % — 0.23 percentage points a year that appear on screen and
    /// never in the account.
    /// </summary>
    [Fact]
    public void Twelve_months_at_seven_percent_grow_by_exactly_seven_percent()
    {
        Assert.Equal(10_700.00m, Cents(Calculator.Project(10_000m, 0m, 12, 7m, 0m)));

        // What the shortcut would have produced, computed the shortcut's way.
        var naiveMonthly = 1m + 7m / 100m / 12m;
        var naive = 10_000m;
        for (var month = 0; month < 12; month++) naive *= naiveMonthly;

        Assert.Equal(10_722.90m, Cents(naive));
        Assert.True(naive - Calculator.Project(10_000m, 0m, 12, 7m, 0m) > 22m,
            "annual/12 overstates a 7 % year by more than 22 € on 10 000 €, which is why it is not used.");

        // The same statement about the factor itself: it compounds to the annual factor, not past it.
        var factor = PensionProjectionCalculator.MonthlyFactor(7m, 0m);
        var compounded = 1m;
        for (var month = 0; month < 12; month++) compounded *= factor;
        Assert.Equal(1.0700000000m, Math.Round(compounded, 10));
    }

    /// <summary>
    /// The contribution convention: a monthly bAV premium is debited at the start of the period and
    /// earns that whole month. End-of-month posting is exactly one month of growth cheaper on every
    /// payment, so the two differ by precisely one monthly factor — which is how this test can pin the
    /// choice rather than merely describe it.
    /// </summary>
    [Fact]
    public void A_contribution_is_paid_at_the_start_of_the_month_and_earns_it()
    {
        var factor = PensionProjectionCalculator.MonthlyFactor(6m, 0m);

        // One month, one payment: at the start of the month it has grown once. At the end it would
        // still be exactly the 100 € that were paid in.
        Assert.Equal(Cents(100m * factor), Cents(Calculator.Project(0m, 100m, 1, 6m, 0m)));
        Assert.True(Calculator.Project(0m, 100m, 1, 6m, 0m) > 100m);

        // Over a year the whole stream is one month of growth ahead of the end-of-month convention.
        var endOfMonth = 0m;
        for (var month = 0; month < 12; month++) endOfMonth = endOfMonth * factor + 100m;

        var startOfMonth = Calculator.Project(0m, 100m, 12, 6m, 0m);
        Assert.True(startOfMonth > endOfMonth);
        Assert.Equal(Cents(endOfMonth * factor), Cents(startOfMonth));
    }

    /// <summary>
    /// A cost percentage is taken off the return in percentage points, which is the definition of
    /// Effektivkosten rather than an approximation of it: 7 % gross with 1 % costs is a flat 6 %. And
    /// zero costs change nothing at all — a cost channel that leaks when it is empty would be worse
    /// than no cost channel.
    /// </summary>
    [Fact]
    public void A_cost_percentage_reduces_the_result_and_zero_costs_change_nothing()
    {
        Assert.Equal(10_600.00m, Cents(Calculator.Project(10_000m, 0m, 12, 7m, 1m)));
        Assert.Equal(Cents(Calculator.Project(10_000m, 0m, 12, 6m, 0m)),
            Cents(Calculator.Project(10_000m, 0m, 12, 7m, 1m)));

        Assert.Equal(10_700.00m, Cents(Calculator.Project(10_000m, 0m, 12, 7m, 0m)));
        Assert.Equal(Calculator.Project(10_000m, 250m, 120, 5m, 0m),
            Calculator.Project(10_000m, 250m, 120, 5m, 0m));
        Assert.True(Calculator.Project(10_000m, 250m, 120, 5m, 0.75m)
                    < Calculator.Project(10_000m, 250m, 120, 5m, 0m));
    }

    /// <summary>No time has passed, so the balance comes back exactly as it went in — not even rounded.</summary>
    [Fact]
    public void Zero_months_returns_the_balance_untouched()
    {
        Assert.Equal(1_234.567m, Calculator.Project(1_234.567m, 500m, 0, 7m, 0.5m));
        Assert.Equal(1_234.567m, Calculator.Project(1_234.567m, 500m, -12, 7m, 0.5m));
    }

    /// <summary>
    /// A negative return shrinks the capital and stops there. Positive money in cannot come out
    /// negative, and a total loss (−100 % a year) is nothing rather than a negative balance.
    /// </summary>
    [Fact]
    public void A_negative_return_shrinks_the_capital_without_inventing_a_debt()
    {
        var shrunk = Calculator.Project(10_000m, 100m, 12, -20m, 0m);
        Assert.True(shrunk > 0m);
        Assert.True(shrunk < 10_000m + 1_200m);
        // 8 000 € left of the balance plus a year of payments that also lost ground.
        Assert.True(shrunk > 8_000m);

        Assert.Equal(0m, Calculator.Project(10_000m, 100m, 12, -100m, 0m));
        Assert.Equal(0m, Calculator.Project(10_000m, 100m, 12, 5m, 105m));
    }

    /// <summary>A part month is not a month of growth: counting it would invent interest.</summary>
    [Fact]
    public void Months_between_counts_whole_months_only()
    {
        Assert.Equal(0, PensionProjectionCalculator.MonthsBetween(new(2026, 1, 15), new(2026, 2, 14)));
        Assert.Equal(1, PensionProjectionCalculator.MonthsBetween(new(2026, 1, 15), new(2026, 2, 15)));
        Assert.Equal(12, PensionProjectionCalculator.MonthsBetween(new(2026, 1, 31), new(2027, 1, 31)));
        Assert.Equal(0, PensionProjectionCalculator.MonthsBetween(new(2026, 5, 1), new(2026, 5, 1)));
        Assert.Equal(0, PensionProjectionCalculator.MonthsBetween(new(2026, 5, 1), new(2020, 5, 1)));
    }

    private static decimal Cents(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}

/// <summary>
/// The variants: the rules that keep a projection from ever becoming a value, and the comparison that must not
/// invent an advantage. FullWorth's store cases, rewritten against <see cref="PensionVariants"/> with the same
/// facts and the same expected numbers. Dropped: currency and FX cases (euro only), membership (a service door).
/// </summary>
public sealed class PensionVariantsTests
{
    private static readonly DateOnly Today = new(2026, 12, 13);
    private static readonly DateOnly Retirement = new(2056, 7, 1);
    private static readonly DateTimeOffset Created = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Running a projection writes nothing: the facts are the same after it, and it did project something.</summary>
    [Fact]
    public void A_projection_writes_nothing()
    {
        var facts = Facts(
            [Contract("Direktversicherer A", out var id)],
            snapshots: [Snapshot(id, 30_000m)],
            contributions: [Contribution(id, employee: 169m, subsidy: 25.35m)]);
        var before = Dump(facts);

        var projection = Assert.Single(Project(facts).Projection!.Contracts);

        Assert.NotNull(projection.ProjectedCapital);
        Assert.True(projection.ProjectedCapital > 30_000m);
        Assert.Equal(before, Dump(facts));
        // The stored balance is still the stated one, not the projection.
        Assert.Equal(30_000m, Assert.Single(facts.Snapshots).Balance);
        Assert.Equal(30_000m, projection.CurrentBalance);
    }

    [Fact]
    public void A_contract_without_a_retirement_date_is_excluded_and_says_why()
    {
        var facts = Facts(
            [Contract("Pensionskasse ohne Datum", out var id, noRetirement: true)],
            snapshots: [Snapshot(id, 12_000m)]);

        var result = Project(facts).Projection!;

        Assert.Empty(result.Contracts);
        var excluded = Assert.Single(result.Excluded);
        Assert.Equal(BavProjectionBlockers.NoRetirementDate, excluded.Blocker);
        Assert.Equal(id, excluded.ContractId);
        // The balance it does have is still reported; only the projection is missing.
        Assert.Equal(12_000m, excluded.CurrentBalance);
        Assert.Null(excluded.ProjectedCapital);
        Assert.Equal(0m, result.TotalProjectedCapital);
        Assert.Equal(0m, result.TotalCurrentBalance);
    }

    [Fact]
    public void A_contract_without_a_snapshot_is_excluded_as_no_balance()
    {
        var facts = Facts([Contract("Ohne Stand", out _)]);
        var excluded = Assert.Single(Project(facts).Projection!.Excluded);
        Assert.Equal(BavProjectionBlockers.NoBalance, excluded.Blocker);
        Assert.Null(excluded.CurrentBalance);
        Assert.Null(excluded.ProjectedCapital);
    }

    [Fact]
    public void A_retirement_date_in_the_past_is_excluded_as_already_due()
    {
        var facts = Facts(
            [Contract("Schon fällig", out var id, retirement: new DateOnly(2025, 1, 1))],
            snapshots: [Snapshot(id, 9_000m)]);
        var result = Project(facts).Projection!;
        Assert.Empty(result.Contracts);
        Assert.Equal(BavProjectionBlockers.AlreadyDue, Assert.Single(result.Excluded).Blocker);
    }

    /// <summary>A guaranteed figure is a fact and is handed through exactly as stated; it never mixes into the projection.</summary>
    [Fact]
    public void A_guaranteed_figure_is_passed_through_and_never_mixed_into_the_projection()
    {
        var facts = Facts(
            [Contract("Direktversicherer G", out var id, factor: 30m)],
            snapshots: [Snapshot(id, 40_000m, guaranteedCapital: 62_500.55m, guaranteedAnnuity: 187.50m)]);

        var result = Project(facts).Projection!;
        var row = Assert.Single(result.Contracts);

        Assert.Equal(62_500.55m, row.GuaranteedCapital);
        Assert.Equal(187.50m, row.GuaranteedMonthlyAnnuity);
        Assert.Equal(62_500.55m, result.TotalGuaranteedCapital);
        Assert.Equal(187.50m, result.TotalGuaranteedMonthlyAnnuity);

        Assert.NotNull(row.ProjectedCapital);
        Assert.NotEqual(row.GuaranteedCapital, row.ProjectedCapital);
        Assert.NotEqual(row.GuaranteedMonthlyAnnuity, row.ProjectedMonthlyAnnuity);
        // Per 10 000 of capital. One cent of tolerance: the annuity is derived from the UNROUNDED capital and
        // rounded once, while this line re-derives it from the rounded capital.
        var expectedAnnuity = row.ProjectedCapital!.Value / 10_000m * 30m;
        Assert.True(Math.Abs(expectedAnnuity - row.ProjectedMonthlyAnnuity!.Value) <= 0.01m,
            $"annuity {row.ProjectedMonthlyAnnuity} is not the capital {row.ProjectedCapital} times the stated factor (expected ~{expectedAnnuity})");
    }

    [Fact]
    public void No_annuity_factor_means_no_projected_monthly_annuity()
    {
        var facts = Facts(
            [Contract("Pensionsfonds ohne Faktor", out var id)],
            snapshots: [Snapshot(id, 25_000m)]);

        var result = Project(facts).Projection!;
        var row = Assert.Single(result.Contracts);

        Assert.NotNull(row.ProjectedCapital);
        Assert.Null(row.ProjectedMonthlyAnnuity);
        Assert.Equal(0m, result.TotalProjectedMonthlyAnnuity);
    }

    /// <summary>Effektivkosten is an aggregate OVER the other kinds, so it replaces their sum; adding it would charge twice.</summary>
    [Fact]
    public void Effektivkosten_replaces_the_sum_of_the_components()
    {
        var components = ProjectedWithCosts(
            Cost("administration_on_capital", 0.3m),
            Cost("fund", 0.5m));
        Assert.Equal(0.8m, components.CostsApplied);

        var aggregate = ProjectedWithCosts(
            Cost("administration_on_capital", 0.3m),
            Cost("fund", 0.5m),
            Cost("effective_cost", 1.1m));

        // 1.1 (the figure that describes the whole contract), not 1.9 (0.3 + 0.5 + 1.1).
        Assert.Equal(1.1m, aggregate.CostsApplied);
        Assert.NotEqual(1.9m, aggregate.CostsApplied);
        Assert.False(aggregate.CostsIncludeEstimates);
    }

    /// <summary>An estimated cost is applied AND reported as an estimate; leaving it out would flatter the projection.</summary>
    [Fact]
    public void An_estimated_cost_is_applied_and_reported_as_estimated()
    {
        var row = ProjectedWithCosts(Cost("fund", 0.6m, estimated: true));
        Assert.Equal(0.6m, row.CostsApplied);
        Assert.True(row.CostsIncludeEstimates);
    }

    [Fact]
    public void Costs_that_are_incurred_or_not_on_capital_or_ended_are_not_charged()
    {
        var row = ProjectedWithCosts(
            Cost("fund", 0.4m),
            Cost("acquisition", 2.0m, timing: "incurred"),
            Cost("administration_fixed", 3.0m, basis: "fixed_amount"),
            Cost("guarantee", 1.0m, until: new DateOnly(2025, 1, 1)));
        Assert.Equal(0.4m, row.CostsApplied);
    }

    /// <summary>A paid-up contract keeps only the costs that say they continue; the newest row per kind wins.</summary>
    [Fact]
    public void A_paid_up_contract_keeps_only_continuing_costs_and_the_newest_row_per_kind()
    {
        var facts = Facts(
            [Contract("Beitragsfrei", out var id, status: "paid_up")],
            snapshots: [Snapshot(id, 10_000m)],
            costs:
            [
                Cost("fund", 0.9m, id: id, effective: new DateOnly(2020, 1, 1), continues: true),
                Cost("fund", 0.7m, id: id, effective: new DateOnly(2024, 1, 1), continues: true),
                Cost("administration_on_capital", 0.5m, id: id, continues: false)
            ]);
        Assert.Equal(0.7m, Assert.Single(Project(facts).Projection!.Contracts).CostsApplied);
    }

    /// <summary>A contribution arrangement that ends stops paying then; the capital keeps growing on its own.</summary>
    [Fact]
    public void A_contribution_that_ends_before_retirement_stops_paying_but_the_capital_goes_on()
    {
        var calculator = new PensionProjectionCalculator();
        var facts = Facts(
            [Contract("Befristet", out var id)],
            snapshots: [Snapshot(id, 10_000m)],
            contributions: [Contribution(id, employee: 100m, until: new DateOnly(2028, 12, 13))]);

        var row = Assert.Single(Project(facts).Projection!.Contracts);

        var months = PensionProjectionCalculator.MonthsBetween(Today, Retirement);
        var expected = calculator.Project(calculator.Project(10_000m, 100m, 24, 5m, 0m), 0m, months - 24, 5m, 0m);
        Assert.Equal(Math.Round(expected, 2, MidpointRounding.AwayFromZero), row.ProjectedCapital);
        Assert.Equal(2_400m, row.EmployeeContributionsAhead);

        var none = Assert.Single(Project(facts, new BavProjectionRequest(ContinueContributions: false)).Projection!.Contracts);
        Assert.Equal(0m, none.EmployeeContributionsAhead);
        Assert.True(none.ProjectedCapital < row.ProjectedCapital);
    }

    /// <summary>With the same return and costs, 50 + 288 is 338: splitting a contribution creates no advantage; a dearer contract names costs.</summary>
    [Fact]
    public void Splitting_a_contribution_across_contracts_creates_no_advantage()
    {
        var half = ContractWith("SPL-A", 1_000m, 50m, 0.5m);
        var rest = ContractWith("SPL-B", 2_000m, 288m, 0.5m);
        var whole = ContractWith("SPL-C", 3_000m, 338m, 0.5m);
        var dearer = ContractWith("SPL-D", 3_000m, 338m, 1.5m);
        var facts = Merge(half, rest, whole, dearer);

        var split = new BavProjectionRequest(ContractIds: [half.Id, rest.Id], ReturnPercent: 5m);
        var single = new BavProjectionRequest(ContractIds: [whole.Id], ReturnPercent: 5m);

        var comparison = PensionVariants.Compare(facts, split, single, Today).Comparison!;

        Assert.True(comparison.SameMoneySameAssumptions);
        Assert.Equal(0m, comparison.CapitalDelta);
        Assert.Equal(0m, comparison.AnnuityDelta);
        Assert.Equal([BavDeltaCause.None], comparison.Cause);
        // The two sides really did project the same money, so the zero is not a zero of nothing.
        Assert.True(comparison.Left.TotalProjectedCapital > 3_000m);
        Assert.Equal(comparison.Left.TotalProjectedCapital, comparison.Right.TotalProjectedCapital);

        var unequal = PensionVariants.Compare(facts, split,
            new BavProjectionRequest(ContractIds: [dearer.Id], ReturnPercent: 5m), Today).Comparison!;

        Assert.False(unequal.SameMoneySameAssumptions);
        Assert.NotEqual(0m, unequal.CapitalDelta);
        // The dearer contract ends up behind, so the right side is the smaller one.
        Assert.True(unequal.CapitalDelta < 0m);
        Assert.Equal([BavDeltaCause.Costs], unequal.Cause);
    }

    /// <summary>Two sides that do not share a return are not a comparison of contracts: not "costs", but different assumptions.</summary>
    [Fact]
    public void Different_returns_are_named_as_different_assumptions()
    {
        var one = ContractWith("ASM-1", 5_000m, 100m, 0.5m);
        var comparison = PensionVariants.Compare(one.Facts,
            new BavProjectionRequest(ContractIds: [one.Id], ReturnPercent: 3m),
            new BavProjectionRequest(ContractIds: [one.Id], ReturnPercent: 7m), Today).Comparison!;

        Assert.False(comparison.SameMoneySameAssumptions);
        Assert.Equal([BavDeltaCause.DifferentAssumptions], comparison.Cause);
        Assert.True(comparison.CapitalDelta > 0m);
    }

    /// <summary>The same money with a different stated annuity factor differs only in the guarantee; capital stays equal.</summary>
    [Fact]
    public void A_different_annuity_factor_is_a_guarantee_difference()
    {
        var a = ContractWith("GUA-A", 5_000m, 100m, 0.5m, factor: 25m);
        var b = ContractWith("GUA-B", 5_000m, 100m, 0.5m, factor: 30m);
        var comparison = PensionVariants.Compare(Merge(a, b),
            new BavProjectionRequest(ContractIds: [a.Id]),
            new BavProjectionRequest(ContractIds: [b.Id]), Today).Comparison!;

        Assert.Equal(0m, comparison.CapitalDelta);
        Assert.NotEqual(0m, comparison.AnnuityDelta);
        Assert.Equal([BavDeltaCause.Guarantee], comparison.Cause);
    }

    /// <summary>A projection is bounded by the same assumption range a stored one is.</summary>
    [Fact]
    public void An_impossible_return_is_refused()
    {
        var outcome = Project(Facts([]), new BavProjectionRequest(ReturnPercent: 250m));
        Assert.Equal(BavProjectionErrors.InvalidReturn, outcome.Error);
        Assert.Null(outcome.Projection);

        var compare = PensionVariants.Compare(Facts([]), new BavProjectionRequest(), new BavProjectionRequest(ReturnPercent: -101m), Today);
        Assert.Equal(BavProjectionErrors.InvalidReturn, compare.Error);
        Assert.Null(compare.Comparison);
    }

    /// <summary>An id that is not among the facts is not found; it never becomes a smaller total.</summary>
    [Fact]
    public void An_unknown_contract_id_is_not_found()
    {
        var facts = Facts([Contract("Bekannt", out _)]);
        var outcome = Project(facts, new BavProjectionRequest(ContractIds: [Guid.NewGuid()]));
        Assert.Equal(BavProjectionErrors.NotFound, outcome.Error);
        Assert.Null(outcome.Projection);
    }

    /// <summary>Without a selection only contracts that still hold capital are projected.</summary>
    [Fact]
    public void Without_a_selection_a_terminated_contract_is_left_out()
    {
        var facts = Facts(
            [Contract("Aktiv", out var active), Contract("Gekündigt", out var gone, status: "terminated")],
            snapshots: [Snapshot(active, 1_000m), Snapshot(gone, 1_000m)]);
        var result = Project(facts).Projection!;
        Assert.Equal(active, Assert.Single(result.Contracts).ContractId);
        Assert.Empty(result.Excluded);
    }

    private static decimal Cents(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Finding 3. Row 1: 100 a month until 2026-12-31; row 2: 120 a month from 2027-01-01. Today 2026-12-13,
    /// retirement 2056-07-01, 10 000 at 5 %: 354 months. Month 0 (13 Dec to 13 Jan) starts under row 1, which
    /// ends before the month is over, so it pays nothing (the whole-month rule). Months 1 to 353 start under
    /// row 2 and pay 120 each: expected = Project(Project(10 000, 0, 1), 120, 353), contributions ahead
    /// 120 x 353 = 42 360. Without the fix only row 1 is read, 0 months are paid and the contributions are 0.
    /// A first row that starts next month (2027-01-01, 100 a month) gives the same shape with 100.
    /// </summary>
    [Fact]
    public void A_contribution_row_that_follows_an_ended_one_is_projected()
    {
        var calculator = new PensionProjectionCalculator();

        var facts = Facts(
            [Contract("Nachfolger", out var id)],
            snapshots: [Snapshot(id, 10_000m)],
            contributions:
            [
                Contribution(id, employee: 100m, until: new DateOnly(2026, 12, 31)),
                Contribution(id, employee: 120m, from: new DateOnly(2027, 1, 1))
            ]);
        var row = Assert.Single(Project(facts).Projection!.Contracts);
        Assert.Equal(354, row.MonthsToRetirement);
        Assert.Equal(Cents(calculator.Project(calculator.Project(10_000m, 0m, 1, 5m, 0m), 120m, 353, 5m, 0m)), row.ProjectedCapital);
        Assert.Equal(42_360m, row.EmployeeContributionsAhead);

        var later = Facts(
            [Contract("Später", out var laterId)],
            snapshots: [Snapshot(laterId, 10_000m)],
            contributions: [Contribution(laterId, employee: 100m, from: new DateOnly(2027, 1, 1))]);
        var laterRow = Assert.Single(Project(later).Projection!.Contracts);
        Assert.Equal(Cents(calculator.Project(calculator.Project(10_000m, 0m, 1, 5m, 0m), 100m, 353, 5m, 0m)), laterRow.ProjectedCapital);
        Assert.Equal(35_300m, laterRow.EmployeeContributionsAhead);
    }

    /// <summary>
    /// Finding 7. Cost 1.0 % until 2027-06-30, 10 000 at 5 %, 354 months. Months 0 to 5 end on or before
    /// 2027-06-13, inside the cost's life; month 6 ends 2027-07-13, after it. Expected =
    /// Project(Project(10 000, 0, 6, 5, 1), 0, 348, 5, 0). CostsApplied stays today's 1.0. Without the fix the
    /// 1.0 % is taken for all 354 months (about 31 800 instead of about 42 000).
    /// </summary>
    [Fact]
    public void A_cost_that_ends_inside_the_horizon_stops_being_charged()
    {
        var calculator = new PensionProjectionCalculator();
        var contract = Contract("Kosten endet", out var id);
        var facts = Facts([contract], [Snapshot(id, 10_000m)],
            costs: [Cost("fund", 1.0m, id: id, until: new DateOnly(2027, 6, 30))]);

        var row = Assert.Single(Project(facts).Projection!.Contracts);

        Assert.Equal(1.0m, row.CostsApplied);
        Assert.Equal(Cents(calculator.Project(calculator.Project(10_000m, 0m, 6, 5m, 1m), 0m, 348, 5m, 0m)), row.ProjectedCapital);
    }

    /// <summary>
    /// Finding 1. Left pays 100 a month to retirement (354 payments), right pays 100 a month until 2028-12-13
    /// (24 payments); both start with 10 000 and carry cost 0.5 %, same horizon 354 months. Starting capital,
    /// first-month contribution, horizon and costs are equal, but the plans differ from month 24 on (100
    /// against 0), so the sides are not the same money: the expected cause is different_assumptions and no
    /// exception. Without the fix the guard compared only the first month's 100, saw "same money", found a
    /// capital difference of tens of thousands and threw InvalidOperationException.
    /// </summary>
    [Fact]
    public void Contribution_plans_that_differ_later_are_different_assumptions_and_do_not_throw()
    {
        var open = Contract("Offen", out var openId);
        var limited = Contract("Befristet", out var limitedId);
        var facts = Facts(
            [open, limited],
            [Snapshot(openId, 10_000m), Snapshot(limitedId, 10_000m)],
            [Contribution(openId, 100m), Contribution(limitedId, 100m, until: new DateOnly(2028, 12, 13))],
            [Cost("administration_on_capital", 0.5m, id: openId), Cost("administration_on_capital", 0.5m, id: limitedId)]);

        var comparison = PensionVariants.Compare(facts,
            new BavProjectionRequest(ContractIds: [openId]),
            new BavProjectionRequest(ContractIds: [limitedId]), Today).Comparison!;

        Assert.False(comparison.SameMoneySameAssumptions);
        Assert.Equal([BavDeltaCause.DifferentAssumptions], comparison.Cause);
        Assert.True(comparison.CapitalDelta < 0m);
    }

    /// <summary>
    /// Finding 2. Left: A (1 000, 50 a month, factor 30) + B (2 000, 288 a month, no factor); right: C
    /// (3 000, 338 a month, factor 30); same cost 0.5 %, same retirement. Both factor sets are {30}, the
    /// capital delta is 0 (same money), but left's annuity counts only A's capital while right's counts all of
    /// it, so the annuity delta is not 0 and the cause is [guarantee]. Without the fix the cause was [none]
    /// with a clear annuity delta.
    /// </summary>
    [Fact]
    public void A_contract_without_a_factor_makes_an_annuity_delta_a_guarantee_difference()
    {
        var a = ContractWith("FAK-A", 1_000m, 50m, 0.5m, factor: 30m);
        var b = ContractWith("FAK-B", 2_000m, 288m, 0.5m);
        var c = ContractWith("FAK-C", 3_000m, 338m, 0.5m, factor: 30m);

        var comparison = PensionVariants.Compare(Merge(a, b, c),
            new BavProjectionRequest(ContractIds: [a.Id, b.Id]),
            new BavProjectionRequest(ContractIds: [c.Id]), Today).Comparison!;

        Assert.Equal(0m, comparison.CapitalDelta);
        Assert.NotEqual(0m, comparison.AnnuityDelta);
        Assert.Equal([BavDeltaCause.Guarantee], comparison.Cause);
    }

    /// <summary>
    /// Finding 4. Today 2026-12-13, retirement 2027-01-01: 19 days ahead, 0 whole months. The contract is
    /// projected with its balance untouched (Project returns it for 0 months): ProjectedCapital 5 000,
    /// MonthsToRetirement 0, nothing excluded. Retirement equal to today stays already_due. Without the fix
    /// 0 months meant already_due for the first date too.
    /// </summary>
    [Fact]
    public void A_retirement_less_than_a_month_ahead_is_projected_and_today_is_already_due()
    {
        var ahead = Facts(
            [Contract("Fast fällig", out var id, retirement: new DateOnly(2027, 1, 1))],
            snapshots: [Snapshot(id, 5_000m)]);
        var result = Project(ahead).Projection!;
        var row = Assert.Single(result.Contracts);
        Assert.Empty(result.Excluded);
        Assert.Equal(5_000m, row.ProjectedCapital);
        Assert.Equal(0, row.MonthsToRetirement);
        Assert.Null(row.Blocker);

        var due = Facts(
            [Contract("Heute fällig", out var dueId, retirement: Today)],
            snapshots: [Snapshot(dueId, 5_000m)]);
        Assert.Equal(BavProjectionBlockers.AlreadyDue, Assert.Single(Project(due).Projection!.Excluded).Blocker);
    }

    /// <summary>
    /// Finding 8. Status paid_up with an open contribution row of 100 and the default request: no
    /// contribution is projected. Expected = Project(10 000, 0, 354, 5, 0), contributions ahead 0. Without
    /// the fix 100 a month was projected for all 354 months.
    /// </summary>
    [Fact]
    public void A_paid_up_contract_takes_no_contribution_even_with_an_open_row()
    {
        var calculator = new PensionProjectionCalculator();
        var facts = Facts(
            [Contract("Beitragsfrei offen", out var id, status: "paid_up")],
            snapshots: [Snapshot(id, 10_000m)],
            contributions: [Contribution(id, employee: 100m)]);

        var row = Assert.Single(Project(facts).Projection!.Contracts);

        Assert.Equal(0m, row.EmployeeContributionsAhead);
        Assert.Equal(Cents(calculator.Project(10_000m, 0m, 354, 5m, 0m)), row.ProjectedCapital);
    }

    /// <summary>
    /// Finding 10. Return 100 %, retirement 90 years ahead (1 080 months), balance 10 000: 10 000 x 2^90 is
    /// about 1.2e31, past decimal.MaxValue (7.9e28). The answer is the code out_of_range, no projection and no
    /// exception, for a projection and for a comparison. Without the fix the OverflowException escaped.
    /// </summary>
    [Fact]
    public void A_capital_past_the_decimal_range_is_an_error_code_not_a_crash()
    {
        var facts = Facts(
            [Contract("Weit weg", out var id, retirement: new DateOnly(2116, 12, 13))],
            snapshots: [Snapshot(id, 10_000m)]);
        var request = new BavProjectionRequest(ReturnPercent: 100m);

        var outcome = Project(facts, request);
        Assert.Equal(BavProjectionErrors.OutOfRange, outcome.Error);
        Assert.Null(outcome.Projection);

        var compare = PensionVariants.Compare(facts, request, request, Today);
        Assert.Equal(BavProjectionErrors.OutOfRange, compare.Error);
        Assert.Null(compare.Comparison);
    }

    /// <summary>
    /// Finding 12. The current snapshot (IsCurrent) has no balance, an older one has 1 000: the contract is
    /// excluded as no_balance, because "current" decides and an old figure is never borrowed (pins the choice).
    /// </summary>
    [Fact]
    public void A_current_snapshot_without_a_balance_is_no_balance_although_an_older_one_has_one()
    {
        var facts = Facts(
            [Contract("Ohne aktuellen Stand", out var id)],
            snapshots:
            [
                new BavSnapshotFacts(id, new DateOnly(2025, 1, 1), false, 1_000m, null, null, Created),
                new BavSnapshotFacts(id, new DateOnly(2026, 1, 1), true, null, null, null, Created)
            ]);
        var excluded = Assert.Single(Project(facts).Projection!.Excluded);
        Assert.Equal(BavProjectionBlockers.NoBalance, excluded.Blocker);
        Assert.Null(excluded.CurrentBalance);
    }

    /// <summary>
    /// Finding 12. A terminated contract named by id is projected: only the default selection leaves it out
    /// (pins the choice). 1 000 at 5 % for 354 months = Project(1 000, 0, 354, 5, 0).
    /// </summary>
    [Fact]
    public void An_explicitly_selected_terminated_contract_is_projected()
    {
        var calculator = new PensionProjectionCalculator();
        var facts = Facts(
            [Contract("Gekündigt gewählt", out var id, status: "terminated")],
            snapshots: [Snapshot(id, 1_000m)]);

        var row = Assert.Single(Project(facts, new BavProjectionRequest(ContractIds: [id])).Projection!.Contracts);

        Assert.Equal(Cents(calculator.Project(1_000m, 0m, 354, 5m, 0m)), row.ProjectedCapital);
    }

    /// <summary>
    /// A contribution month is paid only while month &lt; MonthsBetween(today, ValidUntil). From 31 Jan to
    /// 28 Feb is no whole month (AddMonths would clamp to 28 Feb and pay one), 15 Jan to 15 Mar is two.
    /// </summary>
    [Theory]
    [InlineData(2027, 1, 31, 2027, 2, 28, 0)]
    [InlineData(2027, 1, 15, 2027, 3, 15, 2)]
    public void A_contribution_month_is_paid_only_by_the_whole_month_rule(
        int ty, int tm, int td, int uy, int um, int ud, int paid)
    {
        var facts = Facts(
            [Contract("Befristet", out var id)],
            snapshots: [Snapshot(id, 10_000m)],
            contributions: [Contribution(id, employee: 100m, until: new DateOnly(uy, um, ud))]);

        var outcome = PensionVariants.Project(facts, new BavProjectionRequest(ReturnPercent: 5m), new DateOnly(ty, tm, td));

        Assert.Equal(paid * 100m, Assert.Single(outcome.Projection!.Contracts).EmployeeContributionsAhead);
    }

    /// <summary>
    /// Finding 12. The cause investment_concept. Left: A (0.30, factor 30) + B (0.50, no factor); right: C
    /// (0.80, factor 30); no costs, no contributions, 354 months at 5 %, growth 1.05^29.5 = about 4.2175.
    /// Same money and costs, capital delta 0. Annuity: left A only, 0.30 x 4.2175 / 10 000 x 30 = 0.0038 (0.00);
    /// right 0.80 x 4.2175 / 10 000 x 30 = 0.0101 (0.01); delta 0.01, inside the rounding tolerance, so no
    /// guarantee cause. The funds differ (A and C hold different ISINs), so the last resort names the concept.
    /// </summary>
    // Known limit, not wanted behaviour: see docs/reviews/2026-12-13-pension-projection.md finding 6.
    [Fact]
    public void A_cent_of_annuity_difference_with_different_funds_is_named_investment_concept_known_limit()
    {
        var a = Contract("FON-A", out var aId, factor: 30m);
        var b = Contract("FON-B", out var bId);
        var c = Contract("FON-C", out var cId, factor: 30m);
        var facts = new BavFacts(
            [a, b, c],
            [Snapshot(aId, 0.30m), Snapshot(bId, 0.50m), Snapshot(cId, 0.80m)],
            [],
            [],
            [
                new BavAllocationFacts(aId, new DateOnly(2026, 1, 1), "EXAMPLE0001", null, 100m, 0.2m),
                new BavAllocationFacts(cId, new DateOnly(2026, 1, 1), "EXAMPLE0002", null, 100m, 0.2m)
            ]);

        var comparison = PensionVariants.Compare(facts,
            new BavProjectionRequest(ContractIds: [aId, bId]),
            new BavProjectionRequest(ContractIds: [cId]), Today).Comparison!;

        Assert.Equal(0m, comparison.CapitalDelta);
        Assert.Equal(0.01m, comparison.AnnuityDelta);
        Assert.Equal([BavDeltaCause.InvestmentConcept], comparison.Cause);
    }

    // ---- helpers ----

    private static BavProjectionOutcome Project(BavFacts facts, BavProjectionRequest? request = null) =>
        PensionVariants.Project(facts, request ?? new BavProjectionRequest(ReturnPercent: 5m), Today);

    private static BavContractFacts Contract(
        string provider, out Guid id, DateOnly? retirement = null, decimal? factor = null, string status = "active",
        bool noRetirement = false)
    {
        id = Guid.NewGuid();
        return new BavContractFacts(id, provider, status, noRetirement ? null : retirement ?? Retirement, factor, Created);
    }

    private static BavSnapshotFacts Snapshot(
        Guid id, decimal balance, decimal? guaranteedCapital = null, decimal? guaranteedAnnuity = null) =>
        new(id, new DateOnly(2026, 1, 1), true, balance, guaranteedCapital, guaranteedAnnuity, Created);

    private static BavContributionFacts Contribution(
        Guid id, decimal employee, decimal subsidy = 0m, DateOnly? until = null, DateOnly? from = null) =>
        new(id, from ?? new DateOnly(2020, 1, 1), until, "monthly", employee, 0m, subsidy, Created);

    private static BavCostFacts Cost(
        string kind, decimal percent, Guid? id = null, bool estimated = false, string timing = "ongoing",
        string basis = "percent_of_capital", DateOnly? until = null, DateOnly? effective = null, bool continues = true) =>
        new(id ?? Guid.Empty, kind, basis, percent, timing, effective ?? new DateOnly(2024, 1, 1), until, continues, estimated, Created);

    private static BavFacts Facts(
        IReadOnlyList<BavContractFacts> contracts,
        IReadOnlyList<BavSnapshotFacts>? snapshots = null,
        IReadOnlyList<BavContributionFacts>? contributions = null,
        IReadOnlyList<BavCostFacts>? costs = null) =>
        new(contracts, snapshots ?? [], contributions ?? [], costs ?? [], []);

    /// <summary>One contract with a 10 000 balance and the given costs, projected at 5 %.</summary>
    private static BavContractProjection ProjectedWithCosts(params BavCostFacts[] costs)
    {
        var contract = Contract("Kosten", out var id);
        var facts = Facts([contract], [Snapshot(id, 10_000m)], costs: costs.Select(c => c with { ContractId = id }).ToList());
        return Assert.Single(Project(facts).Projection!.Contracts);
    }

    private sealed record Built(Guid Id, BavFacts Facts);

    /// <summary>A contract with a balance, a running monthly contribution and one capital cost percentage.</summary>
    private static Built ContractWith(string policy, decimal balance, decimal monthly, decimal costPercent, decimal? factor = null)
    {
        var contract = Contract($"Versicherer {policy}", out var id, factor: factor);
        return new Built(id, Facts(
            [contract],
            [Snapshot(id, balance)],
            [Contribution(id, monthly)],
            [Cost("administration_on_capital", costPercent, id: id, effective: new DateOnly(2020, 1, 1))]));
    }

    private static BavFacts Merge(params Built[] parts) => new(
        parts.SelectMany(p => p.Facts.Contracts).ToList(),
        parts.SelectMany(p => p.Facts.Snapshots).ToList(),
        parts.SelectMany(p => p.Facts.Contributions).ToList(),
        parts.SelectMany(p => p.Facts.Costs).ToList(),
        parts.SelectMany(p => p.Facts.Allocations).ToList());

    private static string Dump(BavFacts facts) =>
        string.Join("|", facts.Contracts.Select(c => c.ToString())
            .Concat(facts.Snapshots.Select(s => s.ToString()))
            .Concat(facts.Contributions.Select(c => c.ToString()))
            .Concat(facts.Costs.Select(c => c.ToString())));
}
