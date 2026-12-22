using Base.Core;
using Base.Service;
using Gehalt.Engine;

namespace Gehalt.Salary;

/// <summary>
/// What the page "Übersicht" shows, in one batch: this year month by month, the next salary and how this year's gross compares with last year's. Empty without a history (a saved profile alone is not shown).
/// No JSON door: it serves the page only.
/// </summary>
[NoTool("milestone 1 has no AI tools for the salary data")]
public sealed class ReadYearOverview(Zones zones, TimeProvider time) : Service<None, YearOverview>
{
    public override ServiceInfo Info => new(Op.Read, "salary.read");

    protected override async ValueTask<Result<YearOverview>> Run(Call<None> c)
    {
        var batch = c.Sql.Batch();
        var history = batch.Add(SalaryRows.HistorySql, SalaryRows.ReadHistory, c.UserId);
        var saved = batch.Add(SalaryRows.ProfileSql, SalaryRows.ReadProfile, c.UserId);
        await batch.RunAsync(c.Ct);
        var today = SalaryRows.Today(c.Caller, zones, time);
        var year = today.Year;
        var rows = history.Items;
        var none = new NextSalaryView(null, null, "computed");
        if (rows.Count == 0) return new YearOverview(year, today, false, [], none, null, null, InflationIndex.DataAsOf, false);
        var profile = saved.Items.Count == 0 ? (CompensationProfileInput?)null : saved.Items[0].Profile;
        YearOverview? overview = null;
        if (SalaryRows.Guard(() =>
            {
                var months = Figures.Months(rows, profile, year);
                var last = Figures.Months(rows, profile, year - 1);
                // only two whole years compare; a year started in the middle would say "three times as much"
                decimal? more = null;
                decimal? real = null;
                if (months.Count == 12 && last.Count == 12 && last.All(m => m.Gross > 0m))
                {
                    more = (months.Sum(m => m.Gross) / last.Sum(m => m.Gross) - 1m) * 100m;
                    if (Figures.PriceRise(year) is { } prices) real = Figures.After(more.Value, prices);
                }

                overview = new YearOverview(year, today, true, months, Figures.Next(rows, profile, saved.Items.Count == 0 ? null : saved.Items[0].PayDay, today), more, real,
                    InflationIndex.DataAsOf, real is not null && !InflationIndex.IsKnown(new DateOnly(year, 12, 31)));
            }, "profile.invalid") is { } error) return error;
        return overview!;
    }
}

/// <summary>What the page "Verlauf" shows, in one batch: since the first event, year by year, every change and the next salary. No JSON door: it serves the page only.</summary>
[NoTool("milestone 1 has no AI tools for the salary data")]
public sealed class ReadCareer(Zones zones, TimeProvider time) : Service<None, Career>
{
    public override ServiceInfo Info => new(Op.Read, "salary.read");

    protected override async ValueTask<Result<Career>> Run(Call<None> c)
    {
        var batch = c.Sql.Batch();
        var history = batch.Add(SalaryRows.HistorySql, SalaryRows.ReadHistory, c.UserId);
        var saved = batch.Add(SalaryRows.ProfileSql, SalaryRows.ReadProfile, c.UserId);
        await batch.RunAsync(c.Ct);
        var row = saved.Items.Count == 0 ? ((CompensationProfileInput Profile, int? PayDay, DateTimeOffset UpdatedAt)?)null : saved.Items[0];
        Career? career = null;
        if (SalaryRows.Guard(() => career = Figures.Developed(c.UserId, history.Items, row?.Profile, row?.PayDay, SalaryRows.Today(c.Caller, zones, time)), "profile.invalid") is { } error) return error;
        return career!;
    }
}
