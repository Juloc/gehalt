using Base.Ui;

namespace Gehalt.Salary;

/// <summary>"Übersicht": this year month by month. One read (<see cref="ReadYearOverview"/>); the blocks are parts of their own, so they can move.</summary>
[Page("/", "salary.read")]
public sealed class OverviewPage(ReadYearOverview read) : Page
{
    private YearOverview _year = default!;
    private bool _canWrite;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("salary.write");
        var result = await c.Run(read, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _year = result.Value;
    }

    public override void Define(PageBody page)
    {
        page.Title("nav.overview");
        if (_year.Months.Count == 0)
        {
            page.Add(_year.HasHistory
                ? new EmptyState("wallet", "sal.no_months")
                : new EmptyState("wallet", "sal.empty", null, _canWrite ? "/history/new" : null, "sal.enter"));
        }
        else
        {
            var left = new List<IComponent> { YearStrip.Of(_year), YearChart.Of(_year), MonthSplit.Of(_year) };
            if (_year.RealPercent is not null)
                left.Add(PriceSource.Of(_year.InflationDataAsOf, _year.OutsideIndex, InflationRange.From, InflationRange.Until));
            // two to three: on a computer of 1440 px the table is wide enough for its columns
            page.Add(new PanelRow((2, Parts.Stack([.. left])), (3, MonthTable.Of(_year))));
        }

        if (_canWrite && _year.HasHistory) page.Add(Actions.AddChange());
    }
}
