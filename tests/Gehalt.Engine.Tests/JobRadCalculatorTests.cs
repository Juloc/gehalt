using Gehalt.Engine;

namespace Gehalt.Engine.Tests;

/// <summary>
/// Der Dienstrad-/JobRad-Rechner (#179) - erfundene Zahlen, echte Formeln: die 0,25-%-Regel exakt wie sie
/// JobRad selbst rechnet (UVP geviertelt, auf 100 € abgerundet, 1 % davon), Entgeltpunkte nach §70 SGB VI
/// gegen die 2026er Tabellenwerte (Durchschnittsentgelt 51.944 €, aktueller Rentenwert 42,52 €), und die
/// Grenzfaelle, die das Issue selbst als Akzeptanzkriterien nennt.
/// </summary>
public sealed class JobRadCalculatorTests
{
    private static CompensationProfileInput Salary(decimal annualGross, int children = 0) => new(
        Name: "Test",
        AnnualGross: annualGross,
        StateCode: "BW",
        TaxClass: 1,
        ChildrenUnder25: children,
        TaxYear: 2026);

    private static JobRadLeasingInput Leasing(
        decimal listPrice = 3_000m, decimal rate = 100m, int term = 36,
        bool salaryConversion = true, decimal subsidy = 0m, decimal takeoverPercent = 0m) => new(
        ListPriceGross: listPrice,
        MonthlyLeasingRateGross: rate,
        TermMonths: term,
        SalaryConversion: salaryConversion,
        EmployerSubsidyMonthly: subsidy,
        TakeoverPricePercentOfList: takeoverPercent);

    private static JobRadCashPurchaseInput Cash(decimal price) => new(price);

    [Fact]
    public void MonthlyTaxableBenefit_MatchesTheOfficialTwoStepRoundingExample()
    {
        // JobRads eigenes Beispiel: UVP 2.500 € -> geviertelt 625 € -> abgerundet auf 600 € -> 1 % davon = 6 €.
        // 0,25 % von 2.500 € direkt gerechnet wäre 6,25 € - die zweistufige Rundung trifft das nicht.
        var leasing = new JobRadLeasingInput(ListPriceGross: 2_500m, MonthlyLeasingRateGross: 80m);

        Assert.Equal(6.00m, leasing.MonthlyTaxableBenefit);
    }

    [Fact]
    public void MonthlyTaxableBenefit_IsZeroUnderGehaltsextra()
    {
        // § 3 Nr. 37 EStG: on top of the salary already owed, private use is fully tax- and SV-free.
        var leasing = Leasing(salaryConversion: false);

        Assert.Equal(0m, leasing.MonthlyTaxableBenefit);
    }

    [Fact]
    public void SalaryConversion_CostsRealNetIncome_ButGehaltsextraDoesNot()
    {
        var conversion = JobRadCalculator.Compare(new(Salary(60_000m), Leasing(), Cash(2_400m)));
        var extra = JobRadCalculator.Compare(new(Salary(60_000m), Leasing(salaryConversion: false), Cash(2_400m)));

        Assert.True(conversion.NetMonthlyImpact < 0m);
        Assert.Equal(0m, extra.NetMonthlyImpact);
        Assert.True(conversion.Employer.MonthlySavingsFromLowerContributions > 0m);
        Assert.Equal(0m, extra.Employer.MonthlySavingsFromLowerContributions);
    }

    [Fact]
    public void EmployerSavings_AreOnlyTheEmployerSocialContributions_NotTheConvertedGross()
    {
        // Von Hand: Rate 100 EUR, geldwerter Vorteil 7 EUR (3.000 EUR UVP) -> die SV-Basis sinkt um 93 EUR im Monat
        // = 1.116 EUR im Jahr; Arbeitgeberanteil 21,15 % -> 236,03 EUR im Jahr = 19,67 EUR im Monat. Der Arbeitgeber
        // zahlt die weggefallenen 100 EUR Bruttogehalt als Rate an den Leasinggeber, das ist keine Ersparnis
        // (vorher: 119,67 EUR, weil das umgewandelte Brutto mitgezaehlt wurde).
        var result = JobRadCalculator.Compare(new(Salary(60_000m), Leasing(rate: 100m), Cash(2_400m)));

        Assert.InRange(result.Employer.MonthlySavingsFromLowerContributions, 19.66m, 19.68m);
    }

    [Fact]
    public void EmployerSubsidy_IsPaidOutOfTheSavings_AndCanTurnTheNetBenefitNegative()
    {
        // Von Hand: Zuschuss 40 EUR -> der Arbeitnehmer wandelt nur 60 EUR um; die SV-Basis sinkt um 60 - 7 = 53 EUR
        // im Monat = 636 EUR im Jahr; 21,15 % -> 134,51 EUR = 11,21 EUR im Monat. Davon gehen 40 EUR Zuschuss ab:
        // 11,21 - 40 = -28,79 EUR (vorher: +31,21 EUR "Nutzen").
        var withoutSubsidy = JobRadCalculator.Compare(new(Salary(60_000m), Leasing(rate: 100m), Cash(2_400m)));
        var withSubsidy = JobRadCalculator.Compare(new(Salary(60_000m), Leasing(rate: 100m, subsidy: 40m), Cash(2_400m)));

        Assert.InRange(withSubsidy.Employer.MonthlySavingsFromLowerContributions, 11.20m, 11.22m);
        Assert.Equal(40m, withSubsidy.Employer.MonthlySubsidyPassedToEmployee);
        Assert.InRange(withSubsidy.Employer.MonthlyNetBenefit, -28.80m, -28.78m);
        // Nur die eigenen 60 EUR verlassen noch das Brutto: der Netto-Verlust schrumpft, verschwindet aber nicht.
        Assert.True(withSubsidy.NetMonthlyImpact > withoutSubsidy.NetMonthlyImpact);
        Assert.True(withSubsidy.NetMonthlyImpact < 0m);
    }

    [Fact]
    public void PartYearProfile_GivesTheSameMonthlyFiguresAsAFullYear()
    {
        // Fails without the fix: the annual deltas were scaled by the 4 employed months and then divided by 12,
        // so every monthly figure was a third of the real one.
        var full = JobRadCalculator.Compare(new(Salary(60_000m), Leasing(), Cash(2_400m)));
        var part = JobRadCalculator.Compare(new(Salary(60_000m) with { EmploymentStart = new DateOnly(2026, 9, 1) }, Leasing(), Cash(2_400m)));

        Assert.Equal(full.NetMonthlyImpact, part.NetMonthlyImpact);
        Assert.Equal(full.Employer, part.Employer);
        Assert.Equal(full.SocialBenefitEstimates, part.SocialBenefitEstimates);
        Assert.Equal(full.Pension.LostEntgeltpunkteOverTerm, part.Pension.LostEntgeltpunkteOverTerm);
    }

    [Fact]
    public void PartYearProfile_StillSeesTheContributionCeiling()
    {
        // Fails without the fix: the 4/12 pension base (33.800 EUR) was compared with the full-year ceiling.
        var result = JobRadCalculator.Compare(new(Salary(150_000m) with { EmploymentStart = new DateOnly(2026, 9, 1) }, Leasing(), Cash(2_400m)));

        Assert.True(result.Pension.AboveContributionCeiling);
    }

    [Fact]
    public void SocialBenefitEstimates_UseTheContributoryPay_NotTheCashGrossDelta()
    {
        // Von Hand (60.000 EUR, Rate 100, UVP 3.000 EUR): beitragspflichtiges Entgelt sinkt um 100 - 7 = 93 EUR im
        // Monat. Krankengeld 70 % = -65,10; ALG I 60 % = -55,80; Elterngeld 65 % = -60,45 (vorher: -70,00 usw.).
        var result = JobRadCalculator.Compare(new(Salary(60_000m), Leasing(rate: 100m), Cash(2_400m)));

        Assert.Equal(-65.10m, Estimate(result, "Krankengeld"));
        Assert.Equal(-55.80m, Estimate(result, "Arbeitslosengeld I"));
        Assert.Equal(-60.45m, Estimate(result, "Elterngeld"));
    }

    [Fact]
    public void SocialBenefitEstimates_AreCappedAtTheCeilingOfEachBenefit()
    {
        // 80.000 EUR: Monatsentgelt 6.666,67 EUR liegt ueber der KV-Grenze (69.750 EUR = 5.812,50 EUR) auch nach
        // der Umwandlung -> Krankengeld 0; unter der RV-Grenze (101.400 EUR) -> ALG I wie bei 60.000 EUR: -55,80.
        var result = JobRadCalculator.Compare(new(Salary(80_000m), Leasing(rate: 100m), Cash(2_400m)));

        Assert.Equal(0m, Estimate(result, "Krankengeld"));
        Assert.Equal(-55.80m, Estimate(result, "Arbeitslosengeld I"));
    }

    [Fact]
    public void SocialBenefitEstimates_AreEmptyAboveBothCeilings()
    {
        // 150.000 EUR bleibt ueber beiden Grenzen: das beitragspflichtige Entgelt aendert sich nicht.
        var result = JobRadCalculator.Compare(new(Salary(150_000m), Leasing(rate: 100m), Cash(2_400m)));

        Assert.Empty(result.SocialBenefitEstimates);
    }

    [Fact]
    public void GehaltsextraCostsNothing_AndItsComparisonSaysSo()
    {
        // Der Arbeitgeber zahlt die Rate: eigene Kosten 0, Barkauf 2.400 EUR -> Leasing ist um 2.400 EUR guenstiger.
        // Fails without the fix: the lease total was the full gross rate, 100 x 36 = 3.600 EUR (difference -1.200).
        var result = JobRadCalculator.Compare(new(Salary(60_000m), Leasing(rate: 100m, salaryConversion: false), Cash(2_400m)));

        Assert.Equal(0m, result.TotalLeaseCostUntilOwnership);
        Assert.Equal(2_400m, result.DifferenceLeasingVsCash);
    }

    [Fact]
    public void ConversionLeaseCost_IsTheNetLossOverTheTerm_NotTheGrossRate()
    {
        // Eigene Kosten = Netto-Verlust x 36 Monate (der Steuer- und SV-Vorteil ist schon abgezogen), also unter
        // der Brutto-Rate 100 x 36 = 3.600 EUR. Von Hand grob: 93 EUR weniger Bemessung x ca. 0,57 Abgaben
        // = ca. 53 EUR gespart -> ca. -47 EUR im Monat.
        var result = JobRadCalculator.Compare(new(Salary(60_000m), Leasing(rate: 100m), Cash(2_400m)));

        Assert.InRange(result.NetMonthlyImpact, -55m, -40m);
        Assert.Equal(-result.NetMonthlyImpact * 36m, result.TotalLeaseCostUntilOwnership);
        Assert.Equal(2_400m - result.TotalLeaseCostUntilOwnership, result.DifferenceLeasingVsCash);
    }

    [Fact]
    public void TheInputIsValidated()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => JobRadCalculator.Compare(new(Salary(60_000m), Leasing(term: -36), Cash(2_400m))));
        Assert.Throws<ArgumentOutOfRangeException>(() => JobRadCalculator.Compare(new(Salary(60_000m), Leasing(listPrice: -3_000m), Cash(2_400m))));
        Assert.Throws<ArgumentOutOfRangeException>(() => JobRadCalculator.Compare(new(Salary(60_000m), Leasing(rate: -1m), Cash(2_400m))));
        Assert.Throws<ArgumentOutOfRangeException>(() => JobRadCalculator.Compare(new(Salary(60_000m), Leasing(subsidy: -1m), Cash(2_400m))));
        Assert.Throws<ArgumentOutOfRangeException>(() => JobRadCalculator.Compare(new(Salary(60_000m), Leasing(), Cash(-1m))));
    }

    private static decimal Estimate(JobRadResult result, string label) =>
        result.SocialBenefitEstimates.Single(e => e.Label == label).MonthlyDeltaEstimate;

    [Fact]
    public void PensionImpact_IsZeroWhenAlreadyAboveTheContributionCeiling()
    {
        // 2026 RV/AV-Beitragsbemessungsgrenze West: 101.400 €. 150.000 € liegt weit darüber, und eine
        // Umwandlung von 1.200 €/Jahr bleibt es auch danach - der Kappung, nicht der Umwandlung, unterliegt
        // das Entgelt, also entsteht keine Rentenwirkung.
        var result = JobRadCalculator.Compare(new(Salary(150_000m), Leasing(rate: 100m), Cash(2_400m)));

        Assert.True(result.Pension.AboveContributionCeiling);
        Assert.Equal(0m, result.Pension.LostEntgeltpunkteOverTerm);
        Assert.Equal(0m, result.Pension.MonthlyPensionReductionAtCurrentValue);
    }

    [Fact]
    public void PensionImpact_ComputesRealEntgeltpunkteBelowTheCeiling()
    {
        var result = JobRadCalculator.Compare(new(Salary(60_000m), Leasing(rate: 100m, term: 36), Cash(2_400m)));

        Assert.False(result.Pension.AboveContributionCeiling);
        Assert.Equal(51_944m, result.Pension.AverageEarningsAnnual);
        Assert.Equal(42.52m, result.Pension.CurrentPensionValueMonthly);
        // Von Hand: SV-Bemessung sinkt um rate (100€) minus geldwerter Vorteil (7€/Monat bei 3.000€ UVP) =
        // 93 €/Monat = 1.116 €/Jahr, geteilt durch 51.944 € Durchschnittsentgelt ≈ 0,02149 EP/Jahr, über
        // 3 Jahre Laufzeit ≈ 0,0645 EP, mal 42,52 € aktueller Rentenwert ≈ 2,74 €/Monat weniger Rente.
        Assert.InRange(result.Pension.LostEntgeltpunkteOverTerm, 0.060m, 0.069m);
        Assert.InRange(result.Pension.MonthlyPensionReductionAtCurrentValue, 2.50m, 3.00m);
    }

    [Fact]
    public void PensionImpact_IsZeroUnderGehaltsextra()
    {
        var result = JobRadCalculator.Compare(new(Salary(60_000m), Leasing(salaryConversion: false), Cash(2_400m)));

        Assert.Equal(0m, result.Pension.LostEntgeltpunkteOverTerm);
    }

    [Fact]
    public void TakeoverPrice_IsPartOfTheTotalLeaseCostButNotOfCashPurchase()
    {
        var noTakeover = JobRadCalculator.Compare(new(Salary(60_000m), Leasing(rate: 50m, takeoverPercent: 0m), Cash(2_400m)));
        var withTakeover = JobRadCalculator.Compare(new(Salary(60_000m), Leasing(rate: 50m, takeoverPercent: 20m), Cash(2_400m)));

        // 20 % von 3.000 € UVP = 600 €.
        Assert.Equal(600m, withTakeover.TotalLeaseCostUntilOwnership - noTakeover.TotalLeaseCostUntilOwnership);
        Assert.Equal(noTakeover.ComparableCashPurchaseCost, withTakeover.ComparableCashPurchaseCost);
    }

    [Fact]
    public void CashPurchase_ComparesAgainstTheActualPriceNotTheListPrice()
    {
        // Der Vergleich darf nicht gegen die UVP laufen - ein realistischer Haendlerrabatt macht den Barkauf
        // guenstiger, als die Listenpreise es vermuten liessen.
        var result = JobRadCalculator.Compare(new(
            Salary(60_000m),
            Leasing(listPrice: 3_000m, rate: 90m, term: 36),
            Cash(2_100m)));

        Assert.Equal(2_100m, result.ComparableCashPurchaseCost);
        // Rate 90 EUR: die Umwandlung kostet netto weniger als die 90 EUR Brutto, also ist Leasing hier bei
        // 36 Monaten ohne Uebernahmepreis guenstiger als 2.100 EUR bar: die Differenz ist positiv und gleich
        // 2.100 EUR minus dem Netto-Verlust ueber die Laufzeit.
        Assert.Equal(2_100m + result.NetMonthlyImpact * 36m, result.DifferenceLeasingVsCash);
        Assert.InRange(result.TotalLeaseCostUntilOwnership, 1_300m, 1_800m);
    }

    [Fact]
    public void TaxClasses_ChangeTheNetImpactByTheirMarginalRate()
    {
        // Eine Gehaltsumwandlung kostet netto WENIGER, je hoeher der Grenzsteuersatz an genau dieser Stelle
        // des Einkommens ist - der Fiskus traegt dort einen groesseren Teil der Einbusse mit. Steuerklasse 5
        // hat praktisch keinen eigenen Grundfreibetrag und dadurch den schaerfsten Grenzsteuersatz der drei;
        // Steuerklasse 3 hat den mildesten. Deshalb kostet dieselbe Umwandlung in Klasse 5 am wenigsten Netto
        // und in Klasse 3 am meisten - das Gegenteil von "wer schon mehr Netto hat, spuert es weniger" waere
        // hier die falsche Intuition.
        var class3 = JobRadCalculator.Compare(new(Salary(60_000m) with { TaxClass = 3 }, Leasing(rate: 100m), Cash(2_400m)));
        var class5 = JobRadCalculator.Compare(new(Salary(60_000m) with { TaxClass = 5 }, Leasing(rate: 100m), Cash(2_400m)));

        Assert.True(class5.NetMonthlyImpact > class3.NetMonthlyImpact);
    }

    [Fact]
    public void SocialBenefitEstimates_AreAllMarkedAsEstimatesWithTheirAssumptionShown()
    {
        var withChild = JobRadCalculator.Compare(new(Salary(60_000m, children: 1), Leasing(rate: 100m), Cash(2_400m)));

        Assert.Equal(3, withChild.SocialBenefitEstimates.Count);
        Assert.All(withChild.SocialBenefitEstimates, estimate =>
        {
            Assert.True(estimate.IsEstimate);
            Assert.False(string.IsNullOrWhiteSpace(estimate.Basis));
            Assert.True(estimate.MonthlyDeltaEstimate < 0m);
        });
        Assert.Contains(withChild.SocialBenefitEstimates, e => e.Label == "Arbeitslosengeld I" && e.Basis.Contains("67 %"));
    }

    [Fact]
    public void SocialBenefitEstimates_AreEmptyUnderGehaltsextra()
    {
        var result = JobRadCalculator.Compare(new(Salary(60_000m), Leasing(salaryConversion: false), Cash(2_400m)));

        Assert.Empty(result.SocialBenefitEstimates);
    }
}
