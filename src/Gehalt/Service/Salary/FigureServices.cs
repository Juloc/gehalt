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

    protected override Error? Validate(TimelineQuery input) => input.Check().Error;

    protected override async ValueTask<Result<TimelineView>> Run(Call<TimelineQuery> c)
    {
        var rows = await c.Sql.QueryAsync(SalaryRows.HistorySql, SalaryRows.ReadHistory, c.Ct, c.UserId);
        var today = SalaryRows.Today(c.Caller, zones, time);
        var end = c.In.To ?? today;
        if (c.In.From is { } from && from > end) return FromAfterEnd();
        TimelineView? view = null;
        if (SalaryRows.Guard(() => view = Figures.Timeline(c.UserId, rows, c.In.From, c.In.To, today), "profile.invalid") is { } error) return error;
        return view!;
    }
}

/// <summary>
/// The twelve months of a year, each from the profile in force on its last day (a raise in April shows from April), one engine run per different profile. Every row is "computed": payslips come in milestone 2.
/// A month without a profile in force is left out.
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
        await batch.RunAsync(c.Ct);
        IReadOnlyList<MonthRow> months = [];
        if (SalaryRows.Guard(() => months = Figures.Months(history.Items, saved.Items.Count == 0 ? null : saved.Items[0].Profile, c.In.Year), "profile.invalid") is { } error) return error;
        return months.ToList();
    }
}

/// <summary>
/// The date of the next salary (the usual pay day, a weekend moves to the Friday before) and the regular net and gross of the profile in force that day. All are null when no pay day is saved or no profile is in force.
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
        if (saved.Items.Count == 0) return new NextSalaryView(null, null, "computed");
        NextSalaryView? next = null;
        if (SalaryRows.Guard(() => next = Figures.Next(history.Items, saved.Items[0].Profile, saved.Items[0].PayDay, SalaryRows.Today(c.Caller, zones, time)), "profile.invalid") is { } error) return error;
        return next!;
    }
}
