using Base.Core;
using Base.Service;
using Gehalt.Engine;

namespace Gehalt.Salary;

/// <summary>
/// The timeline of the person from the history chain up to <c>to</c> (today by default, the person's own day, CODE-05): a point for every date the figures can change, each with the year whose rules
/// were really used (<c>RulesTaxYear</c>) and the change against the first point, nominal, by inflation and real. The price index and the day its data ends come with it.
/// </summary>
[ServiceEndpoint("GET", "/api/salary/timeline")]
[NoTool("milestone 1 has no AI tools for the salary data")]
public sealed class ReadTimeline(Zones zones, TimeProvider time) : Service<TimelineQuery, TimelineView>
{
    public override ServiceInfo Info => new(Op.Read, "salary.read");

    private static Error FromAfterEnd() => new(ErrorKind.Invalid, "invalid", "The start is after the end.", new Dictionary<string, string> { ["from"] = Validator.OutOfRange });

    protected override Error? Validate(TimelineQuery input) => input.From is { } f && input.To is { } t && f > t ? FromAfterEnd() : null;

    protected override async ValueTask<Result<TimelineView>> Run(Call<TimelineQuery> c)
    {
        var rows = await c.Sql.QueryAsync(SalaryRows.HistorySql, SalaryRows.ReadHistory, c.Ct, c.UserId);
        var today = SalaryRows.Today(c.Caller, zones, time);
        var end = c.In.To ?? today;
        if (c.In.From is { } from && from > end) return FromAfterEnd();
        ProfileTimeline? timeline = null;
        if (SalaryRows.Guard(() => timeline = ProfileHistory.BuildTimeline([rows], c.UserId, c.In.From, c.In.To, today), "profile.invalid") is { } error) return error;
        var points = timeline!.Points.Select(p => new TimelinePoint(
            p.Date, p.ContractualGrossAnnual, p.EstimatedCashNetAnnual, p.FullWorthCompensationValueAnnual, p.EmployerTotalCostAnnual, p.TaxesAnnual, p.SocialInsuranceAnnual,
            p.GrossIncludingCompanyCarAnnual, p.PurchasingPowerMaintenanceGrossAnnual, p.NominalChangeFromBaselinePercent, p.InflationFromBaselinePercent, p.RealChangeFromBaselinePercent,
            TaxYearTable.Get((ProfileHistory.ResolveAtDate(rows, p.Date)?.TaxYear) ?? p.Date.Year).Year, p.SourceEventId, p.SourceEventTitle)).ToList();
        return new TimelineView(timeline.From, timeline.To, points, timeline.Summary, InflationIndex.Source, InflationIndex.DataAsOf);
    }
}

/// <summary>
/// The twelve months of a year from one run of the engine for the profile in force on 1 July of that year (or the newest one of that year). A month with a confirmed payslip takes the payslip's gross and net and says <c>payslip</c>
/// (ARCHITECTURE 3); the others are "computed". Empty when no profile is in force and no payslip is there.
/// </summary>
[ServiceEndpoint("GET", "/api/salary/months")]
[NoTool("milestone 1 has no AI tools for the salary data")]
public sealed class ReadMonthFigures : Service<MonthsQuery, IReadOnlyList<MonthRow>>
{
    public override ServiceInfo Info => new(Op.Read, "salary.read");

    protected override Error? Validate(MonthsQuery input) => input.Check().Error;

    protected override async ValueTask<Result<IReadOnlyList<MonthRow>>> Run(Call<MonthsQuery> c)
    {
        var batch = c.Sql.Batch();
        var history = batch.Add(SalaryRows.HistorySql, SalaryRows.ReadHistory, c.UserId);
        var saved = batch.Add(SalaryRows.ProfileSql, SalaryRows.ReadProfile, c.UserId);
        var slips = batch.Add("select extract(month from period)::int, gross, net from payslips where user_id = $1 and period >= $2 and period < $3", static r => (Month: r.GetInt32(0), Gross: r.GetDecimal(1), Net: r.GetDecimal(2)), c.UserId, new DateOnly(c.In.Year, 1, 1), new DateOnly(c.In.Year + 1, 1, 1));
        await batch.RunAsync(c.Ct);
        var year = c.In.Year;
        var profile = SalaryRows.InForce(history.Items, saved.Items.Count == 0 ? null : saved.Items[0].Profile, new DateOnly(year, 7, 1))
            ?? SalaryRows.InForce(history.Items, null, new DateOnly(year, 12, 31));
        IReadOnlyList<MonthFigure> months = [];
        if (profile is not null && SalaryRows.Guard(() => months = MonthFigures.For(profile, year), "profile.invalid") is { } error) return error;
        var payslips = slips.Items.ToDictionary(p => p.Month);
        var rows = months.Select(m => payslips.TryGetValue(m.Month, out var p) ? new MonthRow(m.Month, p.Gross, p.Net, "payslip") : new MonthRow(m.Month, m.Gross, m.Net, "computed")).ToList();
        // a person without a profile still sees the months of their payslips
        if (profile is null) rows.AddRange(payslips.Values.OrderBy(p => p.Month).Select(p => new MonthRow(p.Month, p.Gross, p.Net, "payslip")));
        return rows;
    }
}

/// <summary>
/// The date of the next salary (the usual pay day, a weekend moves to the Friday before) and the regular net of the profile in force that day. Both are null when no pay day is saved or no profile is in force.
/// </summary>
[ServiceEndpoint("GET", "/api/salary/next")]
[NoTool("milestone 1 has no AI tools for the salary data")]
public sealed class ReadNextSalary(Zones zones, TimeProvider time) : Service<None, NextSalaryView>
{
    public override ServiceInfo Info => new(Op.Read, "salary.read");

    protected override async ValueTask<Result<NextSalaryView>> Run(Call<None> c)
    {
        var batch = c.Sql.Batch();
        var history = batch.Add(SalaryRows.HistorySql, SalaryRows.ReadHistory, c.UserId);
        var saved = batch.Add(SalaryRows.ProfileSql, SalaryRows.ReadProfile, c.UserId);
        await batch.RunAsync(c.Ct);
        if (saved.Items.Count == 0 || saved.Items[0].PayDay is not { } payDay) return new NextSalaryView(null, null, "computed");
        var date = NextSalary.After(SalaryRows.Today(c.Caller, zones, time), payDay);
        if (SalaryRows.InForce(history.Items, saved.Items[0].Profile, date) is not { } profile) return new NextSalaryView(null, null, "computed");
        CompensationCalculationResult? result = null;
        if (SalaryRows.Guard(() => result = GermanCompensationCalculator.Calculate(SalaryRows.ForYear(profile, date.Year)), "profile.invalid") is { } error) return error;
        return new NextSalaryView(date, result!.EstimatedCashNetMonthly, "computed");
    }
}
