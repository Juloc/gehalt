using Gehalt.Engine;

namespace Gehalt.Engine.Tests;

/// <summary>The explanation of a payout change: the rows add up to it to the cent, the largest first, and what no field explains is <c>other</c>. All numbers are made up.</summary>
public sealed class NetChangeTests
{
    private static PayslipFigures Slip(decimal gross, decimal tax, decimal soli, decimal church, decimal rv, decimal av, decimal kv, decimal pv, decimal bav, decimal payout) =>
        new(new DateOnly(2026, 1, 1), gross, gross - tax - soli - church - rv - av - kv - pv, payout, tax, soli, church, rv, av, kv, pv, BavEmployee: bav);

    private static void AddsUp(PayslipFigures before, PayslipFigures now, (decimal Total, IReadOnlyList<NetChangeRow> Rows) result)
    {
        Assert.Equal(now.Payout - before.Payout, result.Total);
        Assert.Equal(result.Total, result.Rows.Sum(r => r.Delta));
        Assert.Equal(result.Rows.OrderByDescending(r => r.Field != "other" ? Math.Abs(r.Delta) : -1m).Select(r => r.Field), result.Rows.Select(r => r.Field));
    }

    [Fact]
    public void ARaiseShowsInGrossAndTheDeductionsItBrings()
    {
        var before = Slip(5000m, 700m, 0m, 0m, 465m, 65m, 420m, 102m, 0m, 3248m);
        var now = Slip(5400m, 790m, 0m, 0m, 502m, 70m, 453m, 110m, 0m, 3475m);
        var result = NetChange.Explain(before, now);

        AddsUp(before, now, result);
        Assert.Equal(227m, result.Total);
        Assert.Equal("gross", result.Rows[0].Field);
        Assert.Equal(400m, result.Rows[0].Delta);
        Assert.Equal(-90m, result.Rows.Single(r => r.Field == "wage_tax").Delta);
        Assert.DoesNotContain(result.Rows, r => r.Field == "other");
    }

    [Fact]
    public void ABonusMonthIsMostlyGrossAndTax()
    {
        var before = Slip(5000m, 700m, 0m, 0m, 465m, 65m, 420m, 102m, 0m, 3248m);
        var now = Slip(7000m, 1500m, 40m, 0m, 465m, 65m, 420m, 102m, 0m, 4408m);
        var result = NetChange.Explain(before, now);

        AddsUp(before, now, result);
        Assert.Equal(["gross", "wage_tax", "solidarity"], result.Rows.Select(r => r.Field));
        Assert.Equal(2000m, result.Rows[0].Delta);
        Assert.Equal(-800m, result.Rows[1].Delta);
        Assert.Equal(-40m, result.Rows[2].Delta);
    }

    [Fact]
    public void ChurchTaxThatEndsRaisesThePayout()
    {
        var before = Slip(5000m, 700m, 0m, 63m, 465m, 65m, 420m, 102m, 0m, 3185m);
        var now = Slip(5000m, 700m, 0m, 0m, 465m, 65m, 420m, 102m, 0m, 3248m);
        var result = NetChange.Explain(before, now);

        AddsUp(before, now, result);
        var row = Assert.Single(result.Rows);
        Assert.Equal(new NetChangeRow("church_tax", 63m), row);
    }

    [Fact]
    public void WhatNoFieldExplainsIsOther_SoTheRowsAddUpToTheCent()
    {
        // the payout moved by 0.03 more than the fields say (rounding of the payslip) and 25.00 left after the net (a deduction the fields do not know)
        var before = Slip(5000m, 700m, 0m, 0m, 465m, 65m, 420m, 102m, 0m, 3248m);
        var now = Slip(5000m, 700m, 0m, 0m, 465m, 65m, 420m, 102m, 0m, 3223.03m);
        var result = NetChange.Explain(before, now);

        AddsUp(before, now, result);
        var row = Assert.Single(result.Rows);
        Assert.Equal(new NetChangeRow("other", -24.97m), row);
        Assert.Empty(NetChange.Explain(before, before).Rows);
    }
}
