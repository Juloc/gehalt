namespace Gehalt.Engine;

// Ported from FullWorth PensionProjectionStore.cs :83-151 (compare, cause), :152-384 (build, without space,
// membership and FX), :385-478 (costs, blocked, current, running, funds). Pure: facts in, numbers out.
// Time comes in as a parameter, the engine has no clock.

/// <summary>
/// Turns the stored facts of a contract into a projection (docs/inventory/pension.md section 4). It reads,
/// and it reads only: the facts are immutable records and nothing here can write a row, so a scenario the
/// user tried cannot become a stored value.
///
/// Conventions, because each one is a choice a later reader has to be able to check:
///
/// <list type="bullet">
///   <item><b>The horizon starts today, not at the snapshot's date.</b> The newest balance is used as
///     the starting capital without simulating the months since the statement was written. Filling
///     that gap would mean simulating a period that has already happened. <c>BalanceAsOf</c> is reported
///     so the user can see how old the fact is.</item>
///   <item><b>Costs are charged on capital only</b>, as an annual percentage —
///     <see cref="BavContractProjection.CostsApplied"/> is that percentage, in percentage points per
///     year, not an amount. Effektivkosten is preferred when the contract states it because it is the
///     one figure that covers every cost channel at once; otherwise the newest
///     <c>percent_of_capital</c> row per kind is summed. A cost on the contribution, on the
///     contribution sum or on the annuity is not a drag on capital and is not folded in: there is no
///     honest conversion, and inventing one would be inventing a cost.</item>
///   <item><b>A projected monthly annuity exists only where the contract states an annuity factor</b>
///     (monthly annuity per 10 000 of capital).</item>
///   <item><b>A contract that cannot be projected is returned, not dropped</b>: it goes into
///     <c>Excluded</c> with a <see cref="BavProjectionBlockers"/> reason and stays out of the totals.
///     Silence about it would be the bug.</item>
/// </list>
/// </summary>
public static class PensionVariants
{
    /// <summary>Two sides that round a half cent in opposite directions may differ by one; more than that is an arithmetic error.</summary>
    private const decimal RoundingTolerance = 0.01m;

    private static readonly PensionProjectionCalculator Calculator = new();

    public static BavProjectionOutcome Project(BavFacts facts, BavProjectionRequest request, DateOnly today)
    {
        var side = TryBuild(facts, request, today, out var error);
        return new BavProjectionOutcome(side?.Result, error);
    }

    /// <summary>
    /// Two projections of the same money, side by side.
    ///
    /// The honesty rule of the whole feature lives here: with the same return, the same costs and the
    /// same horizon, 50 € + 288 € is 338 €. Splitting a contribution across two contracts produces no
    /// extra compound interest, so when the two sides carry the same money under the same assumptions
    /// the capital delta MUST be zero — and if this code ever computes anything else, the arithmetic is
    /// wrong and the rule still holds. It therefore throws rather than returning a number that
    /// contradicts the claim it ships with.
    /// </summary>
    public static BavComparisonOutcome Compare(
        BavFacts facts, BavProjectionRequest left, BavProjectionRequest right, DateOnly today)
    {
        var a = TryBuild(facts, left, today, out var leftError);
        if (a is null) return new BavComparisonOutcome(Error: leftError);
        var b = TryBuild(facts, right, today, out var rightError);
        if (b is null) return new BavComparisonOutcome(Error: rightError);

        var capitalDelta = Round(b.ProjectedCapital) - Round(a.ProjectedCapital);
        var annuityDelta = Round(b.ProjectedAnnuity) - Round(a.ProjectedAnnuity);

        // "The same money" is more than an equal contribution: the contribution of every month of the
        // horizon (a plan that ends earlier is another plan), an equal starting capital and an equal
        // horizon are part of it, because a contract that runs three years longer is not the same bet.
        var sameReturn = a.Result.ReturnPercent == b.Result.ReturnPercent;
        var sameMoney = sameReturn
                        && Round(a.StartingCapital) == Round(b.StartingCapital)
                        && a.ContributionPlan.Select(Round).SequenceEqual(b.ContributionPlan.Select(Round))
                        && Single(a.Horizons, b.Horizons)
                        && a.Result.Excluded.Count == 0 && b.Result.Excluded.Count == 0;
        var sameCosts = Single(a.CostPercents, b.CostPercents);
        var sameMoneySameAssumptions = sameMoney && sameCosts;

        if (sameMoneySameAssumptions && Math.Abs(capitalDelta) > RoundingTolerance)
            throw new InvalidOperationException(
                "The same money at the same return and the same costs produced a capital difference. " +
                "Splitting a contribution across contracts cannot create compound interest, so the projection arithmetic is wrong.");

        var cause = Cause(a, b, sameMoney, sameCosts, capitalDelta, annuityDelta);

        return new BavComparisonOutcome(
            new BavComparisonResult(a.Result, b.Result, capitalDelta, annuityDelta, cause, sameMoneySameAssumptions));
    }

    /// <summary>
    /// Names what produced the delta. "The same money" comes first: if the two sides are not the same
    /// money at the same return over the same horizon, they are not a like-for-like comparison of
    /// contracts at all, and attributing the difference to costs or to a guarantee would be a claim
    /// about the contracts that the numbers do not support.
    ///
    /// <see cref="BavDeltaCause.InvestmentConcept"/> is the last resort on purpose: at an equal return
    /// the concept cannot move the capital by itself, so it is named only when the funds behind the two
    /// sides genuinely differ and nothing else explains a delta.
    /// </summary>
    private static IReadOnlyList<string> Cause(
        Side a, Side b, bool sameMoney, bool sameCosts, decimal capitalDelta, decimal annuityDelta)
    {
        if (!sameMoney) return [BavDeltaCause.DifferentAssumptions];

        var causes = new List<string>();
        if (!sameCosts) causes.Add(BavDeltaCause.Costs);
        // A different annuity factor or a different guaranteed capital is a guarantee difference: it
        // moves the monthly annuity without moving a cent of capital, which is exactly the case a
        // capital-only comparison would hide.
        if (!Single(a.AnnuityFactors, b.AnnuityFactors) || Round(a.GuaranteedCapital) != Round(b.GuaranteedCapital))
            causes.Add(BavDeltaCause.Guarantee);
        // The same money and costs leave the capital equal, so an annuity that still differs can only
        // come from the factor cover: a contract without a factor adds capital but no annuity.
        if (causes.Count == 0 && Math.Abs(annuityDelta) > RoundingTolerance)
            causes.Add(BavDeltaCause.Guarantee);
        if (causes.Count == 0 && (capitalDelta != 0m || annuityDelta != 0m)
            && !a.Funds.SequenceEqual(b.Funds, StringComparer.Ordinal))
            causes.Add(BavDeltaCause.InvestmentConcept);

        return causes.Count == 0 ? [BavDeltaCause.None] : causes;
    }

    // ---- the projection itself ----

    /// <summary>
    /// <see cref="Build"/> with the one failure the bounded inputs can still reach: a far retirement date
    /// at a high return grows past what <c>decimal</c> holds. That is an input out of range, answered
    /// with a code, not a crash of the whole projection.
    /// </summary>
    private static Side? TryBuild(BavFacts facts, BavProjectionRequest request, DateOnly today, out string? error)
    {
        try
        {
            return Build(facts, request, today, out error);
        }
        catch (OverflowException)
        {
            error = BavProjectionErrors.OutOfRange;
            return null;
        }
    }

    private static Side? Build(BavFacts facts, BavProjectionRequest request, DateOnly today, out string? error)
    {
        error = null;

        // The bound a stored assumption has too, so a stored and a simulated projection cannot disagree
        // about what a plausible assumption is.
        if (request.ReturnPercent is < -100m or > 100m)
        {
            error = BavProjectionErrors.InvalidReturn;
            return null;
        }

        var all = facts.Contracts
            .OrderBy(contract => contract.ProviderName, StringComparer.Ordinal)
            .ThenBy(contract => contract.CreatedAt)
            .ToList();

        List<BavContractFacts> selected;
        if (request.ContractIds is { Count: > 0 } wanted)
        {
            var known = all.Select(contract => contract.Id).ToHashSet();
            // An id the caller does not have is not found: answering with a smaller total instead
            // would hide the mistake inside a plausible number.
            if (wanted.Any(id => !known.Contains(id)))
            {
                error = BavProjectionErrors.NotFound;
                return null;
            }
            selected = all.Where(contract => wanted.Contains(contract.Id)).ToList();
        }
        // No selection means every contract that still holds capital. A terminated or transferred one
        // has no capital of its own left to grow.
        else selected = all.Where(contract => BavContractStatuses.HoldsCapital(contract.Status)).ToList();

        var included = new List<BavContractProjection>();
        var excluded = new List<BavContractProjection>();

        var totalBalance = 0m;
        var totalGuaranteedCapital = 0m;
        var totalProjectedCapital = 0m;
        var totalGuaranteedAnnuity = 0m;
        var totalProjectedAnnuity = 0m;
        var plan = new List<decimal>();
        var costPercents = new SortedSet<decimal>();
        var horizons = new SortedSet<int>();
        var annuityFactors = new SortedSet<decimal>();
        var funds = new List<string>();

        foreach (var contract in selected)
        {
            var current = Current(facts.Snapshots, contract.Id);
            var retirement = request.RetirementDate ?? contract.RetirementDate;

            // The order of the blockers is the order of the missing facts: without a retirement date
            // there is no horizon at all, so nothing else about the contract matters yet.
            if (retirement is null)
            {
                excluded.Add(Blocked(contract, current, BavProjectionBlockers.NoRetirementDate, request.ReturnPercent));
                continue;
            }
            if (current is null || current.Balance is not { } balance)
            {
                excluded.Add(Blocked(contract, current, BavProjectionBlockers.NoBalance, request.ReturnPercent));
                continue;
            }

            // Due means the date is today or past. A date less than a whole month ahead is not due: it has
            // zero months of growth and the balance is projected as it stands.
            var months = PensionProjectionCalculator.MonthsBetween(today, retirement.Value);
            if (retirement.Value <= today)
            {
                excluded.Add(Blocked(contract, current, BavProjectionBlockers.AlreadyDue, request.ReturnPercent));
                continue;
            }

            // What the contract shows today: the figure reported as CostsApplied.
            var (costPercent, costsIncludeEstimates) = Costs(facts.Costs, contract, today);

            // The horizon is projected in segments of equal months. A month takes the contribution row in
            // force at its start (a row that ends and has a successor, or one that starts later, is read
            // in the month it applies) and pays only while month < MonthsBetween(today, ValidUntil), the
            // whole-month rule (a month that ends after the row's end date is not paid, also when
            // AddMonths clamps the day). A cost row follows the same rule with its AppliesUntilDate
            // and drops out after it. Segments chain exactly like one loop would.
            var paidUp = contract.Status == BavContractStatuses.PaidUp;
            var contributing = request.ContinueContributions && !paidUp; // paid up takes no contribution (PM)
            var capital = balance;
            var employeeAhead = 0m;
            var employerAhead = 0m;
            while (plan.Count < months) plan.Add(0m);

            var month = 0;
            while (month < months)
            {
                var (employee, employer, segmentCost) = MonthState(facts, contract, contributing, today, month);
                var end = month + 1;
                while (end < months && MonthState(facts, contract, contributing, today, end) == (employee, employer, segmentCost))
                    end++;

                capital = Calculator.Project(capital, employee + employer, end - month, request.ReturnPercent, segmentCost);
                employeeAhead += employee * (end - month);
                employerAhead += employer * (end - month);
                for (var index = month; index < end; index++) plan[index] += employee + employer;
                costPercents.Add(segmentCost);
                month = end;
            }
            if (months == 0) costPercents.Add(costPercent);

            var projected = capital;

            // Per 10 000 of capital: the factor is what the contract promises per unit, and without one
            // there is no honest way from a capital sum to a monthly pension.
            var projectedAnnuity = contract.GuaranteedAnnuityFactor is { } factor
                ? projected / 10_000m * factor
                : (decimal?)null;

            included.Add(new BavContractProjection(
                contract.Id,
                contract.ProviderName,
                Round(balance),
                current.EffectiveDate,
                current.GuaranteedCapitalAtRetirement,
                current.GuaranteedMonthlyAnnuity,
                Round(projected),
                projectedAnnuity is null ? null : Round(projectedAnnuity.Value),
                request.ReturnPercent,
                months,
                Round(employeeAhead),
                Round(employerAhead),
                costPercent,
                costsIncludeEstimates));

            totalBalance += balance;
            totalGuaranteedCapital += current.GuaranteedCapitalAtRetirement ?? 0m;
            totalGuaranteedAnnuity += current.GuaranteedMonthlyAnnuity ?? 0m;
            totalProjectedCapital += projected;
            totalProjectedAnnuity += projectedAnnuity ?? 0m;
            horizons.Add(months);
            if (contract.GuaranteedAnnuityFactor is { } stated) annuityFactors.Add(stated);
            funds.AddRange(Funds(facts.Allocations, contract.Id));
        }

        funds.Sort(StringComparer.Ordinal);

        var result = new BavProjectionResult(
            request.ReturnPercent,
            included,
            Round(totalBalance),
            Round(totalGuaranteedCapital),
            Round(totalProjectedCapital),
            Round(totalGuaranteedAnnuity),
            Round(totalProjectedAnnuity),
            excluded);

        return new Side(
            result,
            totalBalance,
            plan,
            totalProjectedCapital,
            totalProjectedAnnuity,
            totalGuaranteedCapital,
            costPercents,
            horizons,
            annuityFactors,
            funds);
    }

    /// <summary>
    /// The annual cost percentage the projection charges on capital, plus whether an estimate is in it.
    ///
    /// Only <c>percent_of_capital</c> rows can enter: that is the one basis that is a drag on capital
    /// per year. An <c>incurred</c> cost is left out because it has already been taken off the balance
    /// the projection starts from, and charging it again would take it twice. A paid-up contract keeps
    /// only the costs that say they continue — which is what makes "beitragsfrei ≠ cost-free" arithmetic
    /// rather than a hope.
    ///
    /// Effektivkosten is an aggregate <b>over</b> the other kinds, so it replaces their sum instead of
    /// joining it. A row counts when it still applies on <paramref name="today"/> (the date the caller asks
    /// about: today for the figure shown). With <paramref name="wholeMonth"/> a row counts for month
    /// <c>Month</c> of the projection only while that month is a whole month before its end date
    /// (<c>MonthsBetween</c>), the same rule that lets a contribution month be paid. Where it
    /// is absent the newest row per kind is summed — newest per kind, because two
    /// dated rows for the same kind are a correction and its predecessor, not two costs.
    /// </summary>
    private static (decimal Percent, bool IncludesEstimates) Costs(
        IEnumerable<BavCostFacts> costs, BavContractFacts contract, DateOnly today, (DateOnly From, int Month)? wholeMonth = null)
    {
        var paidUp = contract.Status == BavContractStatuses.PaidUp;
        var applicable = costs.Where(row => row.ContractId == contract.Id
                                            && row.Basis == BavCostTerms.PercentOfCapital
                                            && row.Percent is not null
                                            && row.Timing != BavCostTerms.Incurred
                                            && (row.AppliesUntilDate is null || (wholeMonth is { } w
                                                ? w.Month < PensionProjectionCalculator.MonthsBetween(w.From, row.AppliesUntilDate.Value)
                                                : row.AppliesUntilDate >= today))
                                            && (!paidUp || row.ContinuesWhenPaidUp))
            .ToList();
        if (applicable.Count == 0) return (0m, false);

        var aggregate = applicable
            .Where(row => BavCostTerms.IsAggregate(row.Kind))
            .OrderByDescending(row => row.EffectiveDate).ThenByDescending(row => row.CreatedAt)
            .FirstOrDefault();

        List<BavCostFacts> used = aggregate is not null
            ? [aggregate]
            : applicable
                .Where(row => !BavCostTerms.IsAggregate(row.Kind))
                .GroupBy(row => row.Kind, StringComparer.Ordinal)
                .Select(group => group
                    .OrderByDescending(row => row.EffectiveDate).ThenByDescending(row => row.CreatedAt)
                    .First())
                .ToList();

        // An estimate is applied AND reported as one. Leaving it out would understate the cost, which
        // is the direction that flatters the projection.
        return (used.Sum(row => row.Percent ?? 0m), used.Any(row => row.IsEstimated));
    }

    /// <summary>
    /// What one month of the horizon looks like: the employee and the employer part of the monthly
    /// contribution paid in it, and the capital cost charged in it. Month <c>month</c> starts
    /// <c>today + month</c> months and ends one month later.
    /// </summary>
    private static (decimal Employee, decimal Employer, decimal Cost) MonthState(
        BavFacts facts, BavContractFacts contract, bool contributing, DateOnly today, int month)
    {
        var start = today.AddMonths(month);
        var end = today.AddMonths(month + 1);
        var cost = Costs(facts.Costs, contract, end, (today, month)).Percent;

        var row = contributing ? Running(facts.Contributions, contract.Id, start) : null;
        if (row is null || (row.ValidUntil is { } until && month >= PensionProjectionCalculator.MonthsBetween(today, until))) return (0m, 0m, cost);

        var monthlyFactor = BavContributionCycles.PaymentsPerYear(row.Cycle) / 12m;
        return (row.EmployeeAmount * monthlyFactor,
            (row.EmployerAmount + row.EmployerSubsidyAmount) * monthlyFactor,
            cost);
    }

    private static BavContractProjection Blocked(
        BavContractFacts contract, BavSnapshotFacts? current, string blocker, decimal returnPercent) =>
        new(
            contract.Id,
            contract.ProviderName,
            current?.Balance is { } balance ? Round(balance) : null,
            current?.EffectiveDate,
            current?.GuaranteedCapitalAtRetirement,
            current?.GuaranteedMonthlyAnnuity,
            // No projected figure at all: a blocked contract has no number to show, and a zero would
            // read as one.
            null,
            null,
            returnPercent,
            0,
            0m,
            0m,
            0m,
            false,
            blocker);

    /// <summary>
    /// The newest accepted snapshot. <c>IsCurrent</c> first and the newest effective date as the
    /// fallback — "current" is the newest effective date and not the newest insert, so entering last
    /// year's statement after this year's changes nothing.
    /// </summary>
    private static BavSnapshotFacts? Current(IEnumerable<BavSnapshotFacts> snapshots, Guid contractId)
    {
        var own = snapshots.Where(row => row.ContractId == contractId).ToList();
        return own.FirstOrDefault(row => row.IsCurrent)
               ?? own.OrderByDescending(row => row.EffectiveDate).ThenByDescending(row => row.CreatedAt).FirstOrDefault();
    }

    /// <summary>The arrangement in force on a date. A one-off contribution is never "in force".</summary>
    private static BavContributionFacts? Running(IEnumerable<BavContributionFacts> rows, Guid contractId, DateOnly on) =>
        rows.Where(row => row.ContractId == contractId
                          && row.Cycle != BavContributionCycles.OneOff
                          && row.ValidFrom <= on
                          && (row.ValidUntil is null || row.ValidUntil >= on))
            .OrderByDescending(row => row.ValidFrom)
            .ThenByDescending(row => row.CreatedAt)
            .FirstOrDefault();

    /// <summary>
    /// The fund shape behind a contract, as of its newest allocation date. Only used to tell two
    /// investment concepts apart in a comparison — never to value anything.
    /// </summary>
    private static IEnumerable<string> Funds(IEnumerable<BavAllocationFacts> allocations, Guid contractId)
    {
        var own = allocations.Where(row => row.ContractId == contractId).ToList();
        if (own.Count == 0) return [];
        var newest = own.Max(row => row.EffectiveDate);
        return own.Where(row => row.EffectiveDate == newest)
            .Select(row => $"{row.Isin ?? row.FundName}|{row.WeightPercent}|{row.OngoingChargesPercent}");
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>True when both sets describe one and the same single value — the test for "same assumption".</summary>
    private static bool Single<T>(IReadOnlyCollection<T> left, IReadOnlyCollection<T> right) =>
        left.Count <= 1 && right.Count <= 1 && left.SequenceEqual(right);

    /// <summary>
    /// One side of a comparison: the result the caller sees, plus the facts and the assumption sets the
    /// comparison has to reason about. Unrounded on purpose — the delta is only exactly zero for the same
    /// money if the totals were not each rounded first.
    /// </summary>
    private sealed record Side(
        BavProjectionResult Result,
        decimal StartingCapital,
        IReadOnlyList<decimal> ContributionPlan,
        decimal ProjectedCapital,
        decimal ProjectedAnnuity,
        decimal GuaranteedCapital,
        IReadOnlyCollection<decimal> CostPercents,
        IReadOnlyCollection<int> Horizons,
        IReadOnlyCollection<decimal> AnnuityFactors,
        IReadOnlyList<string> Funds);
}
