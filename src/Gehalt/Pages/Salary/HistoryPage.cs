using Base.Ui;

namespace Gehalt.Salary;

/// <summary>"Verlauf": how the salary developed. One read (<see cref="ReadCareer"/>); the blocks are parts of their own, so they can move.</summary>
[Page("/history", "salary.read")]
public sealed class HistoryPage(ReadCareer read) : Page
{
    private Career _career = default!;
    private bool _canWrite;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("salary.write");
        var result = await c.Run(read, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _career = result.Value;
    }

    public override void Define(PageBody page)
    {
        page.Title("nav.history");
        if (!_career.HasHistory)
        {
            page.Add(new EmptyState("wallet", "sal.empty", null, _canWrite ? "/history/new" : null, "sal.enter"));
            return;
        }

        List<IComponent> left = [];
        if (_career.Totals is { } totals) left.Add(CareerStrip.Of(totals));
        if (_career.Years.Count > 0) left.Add(YearsChart.Of(_career));
        left.Add(NextBox.Of(_career));
        left.Add(PriceSource.Of(_career.InflationDataAsOf, _career.Totals?.FirstYear ?? _career.Today.Year, _career.IndexKnownFrom, _career.IndexKnownUntil));
        page.Add(new PanelRow((2, Parts.Stack([.. left])), (3, ChangeTable.Of(_career, _canWrite))));
        if (_canWrite) page.Add(Actions.AddChange());
    }
}
