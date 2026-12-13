namespace Gehalt.Engine;

/// <summary>
/// Contract states against payslips: does the gross the contract promises match the one the payslip shows? Port of FullWorth's check, rules unchanged; the findings carry figures and codes, no text (I18N-01).
///
/// The running monthly gross is compared: the total gross without the bonus and without the company car benefit, as neither is in the contract salary. A month without a contract state (before the first "valid from") is not compared.
///
/// Two findings. A single month that deviates is a hint (<c>differs</c>). The same deviating gross over at least two months, or up to the last payslip, means the salary seems to have changed without an addendum
/// (<c>change_detected</c>), with the suggestion to add the state from the first of those months.
/// </summary>
public static class ContractReconciliation
{
    private const decimal Tolerance = 1m;
    private const int MaxHints = 3;

    public static IReadOnlyList<ContractHint> Reconcile(IReadOnlyList<ContractStateView> states, IReadOnlyList<PayslipFigures> payslips)
    {
        if (states.Count == 0 || payslips.Count == 0) return [];
        var ordered = states.OrderBy(x => x.State.ValidFrom).ToList();

        var months = payslips
            .GroupBy(x => (x.Period.Year, x.Period.Month))
            .Select(group => group.First())
            .OrderBy(x => x.Period)
            .Select(p => (Month: new DateOnly(p.Period.Year, p.Period.Month, 1), Running: p.Gross - p.Bonus - p.CompanyCar,
                Contract: ordered.LastOrDefault(s => s.State.ValidFrom <= new DateOnly(p.Period.Year, p.Period.Month, DateTime.DaysInMonth(p.Period.Year, p.Period.Month)))?.State.GrossMonthly))
            .Where(x => x.Contract is not null)
            .Select(x => (x.Month, x.Running, Contract: x.Contract!.Value))
            .ToList();

        var hints = new List<ContractHint>();
        for (var i = 0; i < months.Count;)
        {
            var (month, running, contract) = months[i];
            if (Math.Abs(running - contract) <= Tolerance) { i++; continue; }

            // the run of months with the same deviating gross and the same contract state
            var end = i;
            while (end + 1 < months.Count && months[end + 1].Contract == contract
                   && Math.Abs(months[end + 1].Running - running) <= Tolerance
                   && months[end + 1].Month == months[end].Month.AddMonths(1)) end++;
            var lastRun = end == months.Count - 1;

            hints.Add(end > i || lastRun
                ? new("change_detected", month, running, contract, month, running)
                : new("differs", month, running, contract, null, null));
            i = end + 1;
        }
        return hints.AsEnumerable().Reverse().Take(MaxHints).ToList();
    }
}
