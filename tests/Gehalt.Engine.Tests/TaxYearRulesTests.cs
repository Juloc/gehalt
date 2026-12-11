namespace Gehalt.Engine.Tests;

/// <summary>Every result says which year was asked for and whose rules were really used (Gehalt addition).</summary>
public sealed class TaxYearRulesTests
{
    private static CompensationProfileInput Profile(int? year) => new(
        Name: "Test",
        AnnualGross: 60_000m,
        StateCode: "BW",
        TaxClass: 1,
        TaxYear: year);

    [Fact]
    public void A_year_with_rules_of_its_own_uses_them()
    {
        var result = GermanCompensationCalculator.Calculate(Profile(2026));
        Assert.Equal(2026, result.RequestedTaxYear);
        Assert.Equal(2026, result.RulesTaxYear);
    }

    [Fact]
    public void A_year_after_the_newest_rules_uses_the_newest()
    {
        var result = GermanCompensationCalculator.Calculate(Profile(2030));
        Assert.Equal(2030, result.RequestedTaxYear);
        Assert.Equal(2026, result.RulesTaxYear);
    }

    [Fact]
    public void A_year_before_the_first_rules_uses_the_first()
    {
        var result = GermanCompensationCalculator.Calculate(Profile(2010));
        Assert.Equal(2010, result.RequestedTaxYear);
        Assert.Equal(2018, result.RulesTaxYear);
    }

    [Fact]
    public void Without_a_year_the_newest_rules_are_used_and_both_say_so()
    {
        var result = GermanCompensationCalculator.Calculate(Profile(null));
        Assert.Equal(TaxYearTable.LastYear, result.RequestedTaxYear);
        Assert.Equal(TaxYearTable.LastYear, result.RulesTaxYear);
    }
}
