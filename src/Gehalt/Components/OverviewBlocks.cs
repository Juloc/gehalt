using Base.Ui;

namespace Gehalt.Salary;

/// <summary>The number strip of "Übersicht": next salary, this year's net with the gross under it, and more gross than last year.</summary>
public static class YearStrip
{
    public static IComponent Of(YearOverview o) => new Later(s =>
    {
        var next = o.Next is { Date: { } date, Net: { } net }
            ? new NumberBox(Ic.Clock, s.Eur(net), "sal.next") { Sub = s.T("sal.next_sub", ("day", s.Day(date, o.Today))) }
            : new NumberBox(Ic.Clock, "–", "sal.next") { Sub = s.T("sal.no_payday") };
        var year = new NumberBox(Ic.Check, s.Eur(o.Months.Sum(m => m.Net)), "sal.net_year_label")
        {
            LabelText = s.T("sal.net_year", ("year", o.Year.ToString(System.Globalization.CultureInfo.InvariantCulture))),
            Sub = s.T("sal.of_gross", ("gross", s.Eur(o.Months.Sum(m => m.Gross)))),
        };
        var boxes = new List<NumberBox> { next, year };
        if (o.MoreGrossPercent is { } more)
            boxes.Add(new NumberBox(Ic.Activity, s.SignedPercent(more), "sal.more_gross")
            {
                LabelText = s.T("sal.more_gross", ("year", (o.Year - 1).ToString(System.Globalization.CultureInfo.InvariantCulture))),
                Sub = o.RealPercent is { } real ? s.T("sal.real", ("percent", s.SignedPercent(real))) : null,
            });
        return new Card(null, new NumberStrip("sal.salary", [.. boxes]));
    });
}

/// <summary>"Dein Jahr": stacked columns of net, occupational pension, social insurance and taxes per month.</summary>
public static class YearChart
{
    public static IComponent Of(YearOverview o) => new Later(s =>
    {
        var other = o.Months.Any(m => m.Other != 0m);
        List<ChartSeries> series = [ChartSeries.Keyed("sal.net", 6), ChartSeries.Keyed("sal.pension", 2), ChartSeries.Keyed("sal.social", 0), ChartSeries.Keyed("sal.taxes", 4)];
        if (other) series.Add(ChartSeries.Keyed("sal.other", 3));
        var points = Enumerable.Range(1, 12).Select(month =>
        {
            var m = o.Months.FirstOrDefault(x => x.Month == month);
            List<double> values = m is null ? [0, 0, 0, 0] : [(double)Show.Whole(m.Net), (double)Show.Whole(m.Pension), (double)Show.Whole(m.SocialInsurance), (double)Show.Whole(m.Taxes)];
            if (other) values.Add(m is null ? 0 : (double)Show.Whole(m.Other));
            return new ChartPoint(s.T("fmt.month." + month), [.. values]) { Title = s.Month(month) };
        }).ToArray();
        // the chart is a panel of its own, so it stands under its title without a second card
        return Parts.Stack(
            new BlockTitle(new Text(s.T("sal.year_title", ("year", o.Year.ToString(System.Globalization.CultureInfo.InvariantCulture))))),
            new Chart("year", series, points) { Kind = ChartKind.BarsStacked, Height = 260 });
    });
}

/// <summary>"&lt;month&gt;: wohin das Brutto geht": the current month (without it the last one there is).</summary>
public static class MonthSplit
{
    public static IComponent Of(YearOverview o) => new Later(s =>
    {
        var m = o.Months.FirstOrDefault(x => x.Month == o.Today.Month) ?? o.Months[^1];
        return new Card(null,
            new BlockTitle(new Text(s.T("sal.split_title", ("month", s.Month(m.Month))))),
            new ValuesBox([.. Deductions.Lines(s, m, "sal.tax_wage", "sal.social_long")]),
            new Muted(new Text(s.T("sal.rules", ("year", m.RulesTaxYear.ToString(System.Globalization.CultureInfo.InvariantCulture))))));
    });
}

/// <summary>Gross, what goes off and net of a month as lines that add up as they are shown: each amount in whole euros, the social insurance takes what rounding leaves.</summary>
internal static class Deductions
{
    public static (decimal Gross, decimal Taxes, decimal Social, decimal Pension, decimal Other, decimal Net) Rounded(MonthRow m)
    {
        var (gross, taxes, pension, other, net) = (Show.Whole(m.Gross), Show.Whole(m.Taxes), Show.Whole(m.Pension), Show.Whole(m.Other), Show.Whole(m.Net));
        return (gross, taxes, gross - taxes - pension - other - net, pension, other, net);
    }

    public static IEnumerable<ValueLine> Lines(Show s, MonthRow m, string taxKey, string socialKey)
    {
        var r = Rounded(m);
        yield return Parts.Line("sal.gross", s.Eur(r.Gross));
        yield return Parts.Line(taxKey, s.Minus(r.Taxes));
        yield return Parts.Line(socialKey, s.Minus(r.Social));
        if (r.Pension != 0m) yield return Parts.Line("sal.pension", s.Minus(r.Pension));
        if (r.Other != 0m) yield return Parts.Line("sal.other", s.Minus(r.Other));
        yield return Parts.Sum("sal.net", s.Eur(r.Net));
    }
}

/// <summary>"Monate", newest first; a row folds open to the split and why the month is what it is.</summary>
public static class MonthTable
{
    private sealed record Line(string Month, string Gross, string Deductions, string Net, string PhoneGross, IComponent Detail);

    private static readonly Column<Line>[] Columns =
    [
        new("sal.col.month", static (ref Html h, Line r) => h.Text(r.Month)) { Width = ColumnWidth.Medium },          // 44 % would cut the amounts, 8rem would break "September"
        new("sal.gross", static (ref Html h, Line r) => h.Text(r.Gross)) { End = true, PhoneText = static r => r.PhoneGross },
        new("sal.col.deductions", static (ref Html h, Line r) => h.Text(r.Deductions)) { End = true, PhoneHide = true },
        new("sal.net", static (ref Html h, Line r) => h.Text(r.Net)) { End = true },
        new("sal.col.source", static (ref Html h, Line r) => Badge.Write(ref h, "sal.computed", BadgeKind.Wait)) { State = true },
    ];

    public static IComponent Of(YearOverview o) => new Later(s =>
    {
        var lines = o.Months.OrderByDescending(m => m.Month).Select(m =>
        {
            var r = Deductions.Rounded(m);
            var why = m.Why.Select(w => (IComponent)new Muted(new Text(Why(s, m, w)))).ToArray();
            IComponent detail = new PanelRow(
                (1, new ValuesBox([.. Deductions.Lines(s, m, "sal.taxes", "sal.social")])),
                (1, Parts.Stack([new BlockTitle(new T("sal.why")), .. why])));
            return new Line(s.Month(m.Month), s.Eur(r.Gross), s.Eur(r.Gross - r.Net), s.Eur(r.Net), s.T("sal.gross_of", ("gross", s.Eur(r.Gross))), detail);
        }).ToArray();
        return new Table<Line>(lines, Columns, "sal.empty")
        {
            LabelKey = "sal.months",
            Explorer = true,
            Head = new El(Tag.Div, new BlockTitle(new T("sal.months"))),
            Detail = static (ref Html h, Line r) => r.Detail.Write(ref h),
        };
    });

    private static string Why(Show s, MonthRow m, MonthWhy w)
    {
        var previous = s.Month(m.Month == 1 ? 12 : m.Month - 1);
        var lead = m.Change switch
        {
            > 0 => s.T("sal.why.more", ("month", previous)) + " ",
            < 0 => s.T("sal.why.less", ("month", previous)) + " ",
            _ => "",
        };
        return w.Kind switch
        {
            "event" => lead + (w.Percent is { } p
                ? s.T("sal.why.event_gross", ("title", w.Title!), ("percent", s.SignedPercent(p)), ("day", s.Long(w.Date!.Value)))
                : s.T("sal.why.event", ("title", w.Title!), ("day", s.Long(w.Date!.Value)))),
            "thirteenth" or "fourteenth" or "bonus" or "oneoff" => lead + s.T("sal.why." + w.Kind, ("amount", s.Eur(w.Amount!.Value))),
            "after_special" => lead + s.T("sal.why.after_special", ("month", previous)),
            _ => s.T("sal.why." + w.Kind),
        };
    }
}
