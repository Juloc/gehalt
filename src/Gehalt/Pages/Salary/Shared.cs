using Base.Ui;
using Gehalt.Engine;

namespace Gehalt.Salary;

internal static class Actions
{
    public static ActionBar AddChange() => new(null, null, new LinkButton("/history/new", "sal.add_change", ButtonKind.Primary) { IconName = Ic.Plus }) { Pill = true };
}

internal static class InflationRange
{
    public static DateOnly From => InflationIndex.FirstKnownDate;
    public static DateOnly Until => InflationIndex.LastKnownDate;
}
