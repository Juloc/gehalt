using System.Globalization;
using Base.Ui;

namespace Gehalt.Salary;

/// <summary>Since the first event: gross, net and the net after prices.</summary>
public static class CareerStrip
{
    public static IComponent Of(CareerTotals t) => new Later(s =>
    {
        var year = t.FirstYear.ToString(CultureInfo.InvariantCulture);
        return new Card(null, new NumberStrip("sal.since_start",
            new NumberBox(Ic.Activity, s.SignedPercent(t.GrossPercent), "sal.gross") { LabelText = s.T("sal.gross_since", ("year", year)) },
            new NumberBox(Ic.Activity, s.SignedPercent(t.NetPercent), "sal.net") { LabelText = s.T("sal.net_since", ("year", year)) },
            new NumberBox(Ic.Activity, s.SignedPercent(t.RealPercent), "sal.after_prices") { Sub = s.T("sal.prices", ("percent", s.SignedPercent(t.PricePercent))) }));
    });
}

/// <summary>Gross, net and net in the prices of the first year, a group of columns per year.</summary>
public static class YearsChart
{
    public static IComponent Of(Career c) => new Later(s =>
    {
        var series = new[]
        {
            ChartSeries.Keyed("sal.gross", 0), ChartSeries.Keyed("sal.net", 6),
            new ChartSeries(s.T("sal.net_real", ("year", c.Years[0].Year.ToString(CultureInfo.InvariantCulture))), 2),
        };
        var points = c.Years.Select(y => new ChartPoint(y.Year.ToString(CultureInfo.InvariantCulture), [(double)Show.Whole(y.Gross), (double)Show.Whole(y.Net), (double)Show.Whole(y.NetInFirstPrices)])).ToArray();
        return Parts.Stack(new BlockTitle(new T("sal.per_year")), new Chart("years", series, points) { Kind = ChartKind.Bars, Height = 260 });
    });
}

/// <summary>"Nächstes Gehalt".</summary>
public static class NextBox
{
    public static IComponent Of(Career c) => new Later(s => c.Next is { Date: { } date, Net: { } net, Gross: { } gross }
        ? new Card("sal.next", new ValuesBox(
            new ValueLine(new Text(s.Day(date, c.Today)), new El(Tag.Strong, new Text(s.Eur(net)))),
            Parts.Line("sal.gross", s.Eur(gross)),
            new ValueLine(new T("sal.col.source"), Badge.Wait("sal.computed"))))
        : new Card("sal.next", new Muted("sal.no_payday")));
}

/// <summary>
/// Where the price index comes from and up to which month it has data (DECISIONS 13), as quiet lines: the newest months are always missing, that is no warning. A span that starts before the index is one: its first years
/// count no price rise at all.
/// </summary>
public static class PriceSource
{
    public static IComponent Of(string dataAsOf, int firstYear, DateOnly from, DateOnly until) => new Later(s =>
    {
        var day = DateOnly.ParseExact(dataAsOf, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        List<IComponent> lines = [new Muted(new Text(s.T("sal.source", ("date", s.Date(day)))))];
        lines.Insert(0, new Muted(new Text(s.T("sal.prices_until", ("month", s.Month(until.Month)), ("year", until.Year.ToString(CultureInfo.InvariantCulture))))));
        if (firstYear < from.Year) lines.Add(Notice.Warn(new Text(s.T("sal.before_index", ("from", s.Date(from))))));
        return Parts.Stack([.. lines]);
    });
}

/// <summary>"Was sich geändert hat", newest first; a row folds open to before and after.</summary>
public static class ChangeTable
{
    private sealed record Line(string Title, string Date, string Type, string Effect, IComponent Detail);

    private static readonly Column<Line>[] Columns =
    [
        new("sal.col.change", static (ref Html h, Line r) => h.Text(r.Title)) { Wrap = true, Width = ColumnWidth.Medium },          // the dates, kinds and effects must not be cut
        new("sal.col.from", static (ref Html h, Line r) => h.Text(r.Date)),
        new("sal.col.type", static (ref Html h, Line r) => Badge.Category("sal.type." + r.Type, Tone(r.Type)).Write(ref h)) { PhoneHide = true },
        new("sal.col.effect", static (ref Html h, Line r) => h.Text(r.Effect)) { End = true },
    ];

    public static IComponent Of(Career c, bool canWrite) => new Later(s =>
    {
        var lines = c.Steps.Select(step => new Line(step.Entry.Title, s.Long(step.Entry.EffectiveDate), step.Entry.EventType, Effect(s, step), Detail(s, step, canWrite))).ToArray();
        return new Table<Line>(lines, Columns, "sal.empty")
        {
            LabelKey = "sal.changes",
            Explorer = true,
            Head = new El(Tag.Div, new BlockTitle(new T("sal.changes"))),
            Detail = static (ref Html h, Line r) => r.Detail.Write(ref h),
        };
    });

    /// <summary>The colour of a kind: money, job, pension, what the state takes, the family and the rest.</summary>
    private static string Tone(string type) => type switch
    {
        "salary" or "benefit" or "company-car" => "cat-6",
        "job" or "worktime" => "cat-0",
        "pension" => "cat-2",
        "tax" or "insurance" => "cat-4",
        "marriage" or "child" or "family" => "cat-3",
        _ => "cat-5",
    };

    private static string Effect(Show s, CareerStep step)
    {
        var (now, was) = (step.Entry, step.Previous);
        if (was is null) return s.Eur(now.ContractualGrossAnnual);
        if (now.ContractualGrossAnnual != was.ContractualGrossAnnual && was.ContractualGrossAnnual > 0m) return s.SignedPercent((now.ContractualGrossAnnual / was.ContractualGrossAnnual - 1m) * 100m);
        var pension = now.Profile.OccupationalPension?.EmployeeContributionMonthly ?? 0m;
        if (pension != (was.Profile.OccupationalPension?.EmployeeContributionMonthly ?? 0m)) return s.T("sal.per_month", ("amount", s.Eur(pension)));
        return s.T("sal.net_change", ("amount", s.Change(now.EstimatedCashNetMonthly - was.EstimatedCashNetMonthly)));
    }

    private static IComponent Detail(Show s, CareerStep step, bool canWrite)
    {
        var (now, was) = (step.Entry, step.Previous);
        List<ValueLine> values = was is null
            ? [Parts.Line("sal.gross_year", s.Eur(now.ContractualGrossAnnual)), Parts.Sum("sal.net_month", s.Eur(now.EstimatedCashNetMonthly))]
            :
            [
                Parts.Line("sal.gross_before", s.Eur(was.ContractualGrossAnnual)),
                Parts.Line("sal.gross_after", s.Eur(now.ContractualGrossAnnual)),
                Parts.Sum("sal.more_net", s.Change(now.EstimatedCashNetMonthly - was.EstimatedCashNetMonthly)),
            ];
        List<IComponent> words = [];
        if (step is { PricePercent: { } prices, RealPercent: { } real })
        {
            words.Add(new BlockTitle(new T("sal.after_prices")));
            words.Add(new Muted(new Text(s.T("sal.after_prices_text", ("prices", s.Percent(prices)), ("real", s.SignedPercent(real))))));
        }
        else if (was is not null && step.PricePercent is null) words.Add(new Muted("sal.no_index"));
        if (!string.IsNullOrEmpty(now.Note)) words.Add(new Muted(new Text(now.Note)));
        if (canWrite) words.Add(new El(Tag.Div, new LinkButton("/history/" + now.Id, "common.edit", ButtonKind.Outline) { IconName = Ic.Edit }).Class("cluster"));
        return new PanelRow((1, new ValuesBox([.. values])), (1, Parts.Stack([.. words])));
    }
}
