using Gehalt.Engine;

namespace Gehalt.Salary;

/// <summary>
/// The figures the services and pages show, from the rows of one person: the months of a year, the next salary, the timeline and how the salary developed. Pure: the rows and the day come from the caller.
/// </summary>
internal static class Figures
{
    /// <summary>The twelve months (only those with a profile in force on their last day), each with the profile in force then: one engine run per different profile, not twelve.</summary>
    public static IReadOnlyList<MonthRow> Months(IReadOnlyList<RawHistoryRow> rows, CompensationProfileInput? saved, int year)
    {
        var runs = new Dictionary<string, IReadOnlyList<MonthFigure>>(StringComparer.Ordinal);
        MonthFigure? At(int y, int month, out CompensationProfileInput? profile)
        {
            profile = SalaryRows.InForce(rows, saved, new DateOnly(y, month, DateTime.DaysInMonth(y, month)));
            if (profile is null) return null;
            var key = y + SalaryRows.Json(profile);
            if (!runs.TryGetValue(key, out var run)) runs[key] = run = MonthFigures.For(profile, y);
            return run[month - 1];
        }

        var entries = rows.Count == 0 ? [] : ProfileHistory.BuildEntries(rows, Guid.Empty);
        var result = new List<MonthRow>(12);
        var before = year > 1900 ? At(year - 1, 12, out _) : null;
        for (var month = 1; month <= 12; month++)
        {
            var figure = At(year, month, out _);
            if (figure is null) { before = null; continue; }
            var change = before is null ? (int?)null : Math.Abs(figure.Net - before.Net) < 1m ? 0 : figure.Net > before.Net ? 1 : -1;
            result.Add(new MonthRow(month, figure.Gross, figure.Net, "computed", figure.Taxes, figure.SocialInsurance, figure.Pension, figure.Other, MonthFigures.RulesYear(year), change,
                Why(entries, year, month, figure, before, change)));
            before = figure;
        }

        return result;
    }

    private static List<MonthWhy> Why(IReadOnlyList<ProfileHistoryEntry> entries, int year, int month, MonthFigure figure, MonthFigure? before, int? change)
    {
        var why = new List<MonthWhy>();
        foreach (var e in entries.Where(e => e.EffectiveDate.Year == year && e.EffectiveDate.Month == month))
        {
            var was = e.Calculation.ContractualGrossAnnual - (e.DeltaFromPrevious?.GrossAnnual ?? 0m);
            var percent = e.DeltaFromPrevious is { GrossAnnual: not 0m } d && was > 0m ? Math.Round(d.GrossAnnual / was * 100m, 1) : (decimal?)null;
            why.Add(new MonthWhy("event", Title: e.Title, Date: e.EffectiveDate, Percent: percent));
        }

        if (figure.Thirteenth > 0m) why.Add(new MonthWhy("thirteenth", figure.Thirteenth));
        if (figure.Fourteenth > 0m) why.Add(new MonthWhy("fourteenth", figure.Fourteenth));
        if (figure.Bonus > 0m) why.Add(new MonthWhy("bonus", figure.Bonus));
        if (figure.OneOff > 0m) why.Add(new MonthWhy("oneoff", figure.OneOff));
        if (why.Count > 0) return why;
        if (before is not null && before.Thirteenth + before.Fourteenth + before.Bonus + before.OneOff > 0m) why.Add(new MonthWhy("after_special"));
        else if (change is { } c) why.Add(new MonthWhy(c == 0 ? "same" : "changed"));
        return why;
    }

    /// <summary>The next pay day with the regular net and gross of the profile in force that day.</summary>
    public static NextSalaryView Next(IReadOnlyList<RawHistoryRow> rows, CompensationProfileInput? saved, int? payDay, DateOnly today)
    {
        var none = new NextSalaryView(null, null, "computed");
        if (payDay is not { } day) return none;
        var date = NextSalary.After(today, day);
        if (SalaryRows.InForce(rows, saved, date) is not { } profile) return none;
        var result = GermanCompensationCalculator.Calculate(SalaryRows.ForYear(profile, date.Year));
        var payments = profile.SalaryPaymentsPerYear is >= 12 and <= 14 ? profile.SalaryPaymentsPerYear : 12;
        return new NextSalaryView(date, result.EstimatedCashNetMonthly, "computed", Math.Round(profile.AnnualGross / payments, 2, MidpointRounding.AwayFromZero));
    }

    public static TimelineView Timeline(Guid owner, IReadOnlyList<RawHistoryRow> rows, DateOnly? from, DateOnly? to, DateOnly today)
    {
        var timeline = ProfileHistory.BuildTimeline([new HistoryChain(owner, rows)], from, to, today);
        var points = timeline.Points.Select(p => new TimelinePoint(
            p.Date, p.ContractualGrossAnnual, p.EstimatedCashNetAnnual, p.FullWorthCompensationValueAnnual, p.EmployerTotalCostAnnual, p.TaxesAnnual, p.SocialInsuranceAnnual,
            p.GrossIncludingCompanyCarAnnual, p.PurchasingPowerMaintenanceGrossAnnual, p.NominalChangeFromBaselinePercent, p.InflationFromBaselinePercent, p.RealChangeFromBaselinePercent,
            TaxYearTable.Get((ProfileHistory.ResolveAtDate(rows, p.Date)?.TaxYear) ?? p.Date.Year).Year, p.SourceEventId, p.SourceEventTitle, p.InflationOutsideIndex)).ToList();
        return new TimelineView(timeline.From, timeline.To, points, timeline.Summary, InflationIndex.Source, InflationIndex.DataAsOf, timeline.Summary?.InflationOutsideIndex ?? false);
    }

    /// <summary>The price rise of <paramref name="year"/> against the year before in per cent (the year's average, for the newest year its latest month); null where the index knows neither.</summary>
    public static decimal? PriceRise(int year)
    {
        if (year - 1 < InflationIndex.EarliestYear || year > InflationIndex.LastKnownDate.Year) return null;
        return (Index(year) / Index(year - 1) - 1m) * 100m;
    }

    private static decimal Index(int year) => InflationIndex.GetIndex(new DateOnly(year, 12, 31));

    /// <summary>The change after a price rise, both in per cent.</summary>
    public static decimal After(decimal percent, decimal prices) => ((1m + percent / 100m) / (1m + prices / 100m) - 1m) * 100m;

    private static decimal Percent(decimal from, decimal to) => from <= 0m ? 0m : (to / from - 1m) * 100m;

    public static Career Developed(Guid owner, IReadOnlyList<RawHistoryRow> rows, CompensationProfileInput? saved, int? payDay, DateOnly today)
    {
        var entries = ProfileHistory.BuildEntries(rows, owner).Select(SalaryRows.View).ToList();
        var steps = new List<CareerStep>(entries.Count);
        for (var i = entries.Count - 1; i >= 0; i--)
        {
            var (entry, previous) = (entries[i], i > 0 ? entries[i - 1] : null);
            var prices = PriceRise(entry.EffectiveDate.Year);
            var gross = previous is null ? 0m : Percent(previous.ContractualGrossAnnual, entry.ContractualGrossAnnual);
            steps.Add(new CareerStep(entry, previous, prices, previous is null || prices is null || gross == 0m ? null : After(gross, prices.Value)));
        }

        var timeline = rows.Count == 0 || rows.Min(r => r.EffectiveDate) > today ? null : Timeline(owner, rows, null, null, today);
        var years = new List<CareerYear>();
        CareerTotals? totals = null;
        if (timeline is { Points.Count: > 0 })
        {
            var first = timeline.Points[0];
            var last = timeline.Points[^1];
            var firstYear = first.Date.Year;
            // the profile in force at the end of each year (today for this one)
            foreach (var year in timeline.Points.GroupBy(p => p.Date.Year))
            {
                var p = year.Last();
                years.Add(new CareerYear(year.Key, p.ContractualGrossAnnual, p.EstimatedCashNetAnnual, Math.Round(p.EstimatedCashNetAnnual * Index(firstYear) / Index(year.Key), 2)));
            }

            var net = Percent(first.EstimatedCashNetAnnual, last.EstimatedCashNetAnnual);
            totals = new CareerTotals(firstYear, last.NominalChangePercent, net, last.InflationPercent, After(net, last.InflationPercent));
        }

        return new Career(today, rows.Count > 0, totals, years, steps, Next(rows, saved, payDay, today), InflationIndex.DataAsOf, timeline?.InflationOutsideIndex ?? false,
            InflationIndex.FirstKnownDate, InflationIndex.LastKnownDate);
    }
}
