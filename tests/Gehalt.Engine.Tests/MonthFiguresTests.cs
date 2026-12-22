namespace Gehalt.Engine.Tests;

public sealed class MonthFiguresTests
{
    private static CompensationProfileInput Profile(int payments = 12, decimal bonus = 0m) => new(
        Name: "Test",
        AnnualGross: 60_000m,
        AnnualBonus: bonus,
        SalaryPaymentsPerYear: payments,
        StateCode: "BW",
        TaxClass: 1,
        HealthInsuranceAdditionalRatePercent: 2.9m);

    private static void AssertSums(CompensationProfileInput profile, int year = 2026)
    {
        var months = MonthFigures.For(profile, year);
        var result = GermanCompensationCalculator.Calculate(profile with { TaxYear = year });
        var oneOffs = (profile.OneOffPayments ?? []).Sum(x => x.Amount);
        Assert.Equal(12, months.Count);
        Assert.Equal(Enumerable.Range(1, 12), months.Select(x => x.Month));
        Assert.Equal(result.CashGrossAnnual + oneOffs, months.Sum(x => x.Gross));
        Assert.Equal(result.EstimatedCashNetAnnual, months.Sum(x => x.Net));
        // every month: gross minus what goes off is the net, and the deductions of the year are the engine's
        Assert.All(months, m => Assert.Equal(m.Net, m.Gross - m.Taxes - m.SocialInsurance - m.Pension - m.Other));
        Assert.Equal(result.Taxes.EstimatedIncomeTaxAnnual + result.Taxes.EstimatedSolidaritySurchargeAnnual + result.Taxes.EstimatedChurchTaxAnnual, months.Sum(x => x.Taxes));
        Assert.Equal(result.OccupationalPension.EmployeeContributionAnnual, months.Sum(x => x.Pension));
        Assert.InRange(months.Sum(x => x.SocialInsurance) - result.SocialInsurance.TotalAnnual, -0.05m, 0.05m);
    }

    [Fact]
    public void Pension_and_the_own_cost_of_a_car_are_deductions_of_each_month()
    {
        var profile = Profile(payments: 13, bonus: 2_000m) with
        {
            ChurchTax = true,
            OccupationalPension = new OccupationalPensionInput(100m, 20m),
            CompanyCar = new CompanyCarInput(true, ListPrice: 40_000m, EmployeeContributionMonthly: 50m),
        };
        var months = MonthFigures.For(profile, 2026);

        Assert.All(months, m => { Assert.Equal(100m, m.Pension); Assert.Equal(50m, m.Other); });
        AssertSums(profile);
    }

    [Fact]
    public void Twelve_payments_are_twelve_equal_months()
    {
        var profile = Profile();
        var months = MonthFigures.For(profile, 2026);
        var result = GermanCompensationCalculator.Calculate(profile with { TaxYear = 2026 });

        Assert.All(months, m => Assert.Equal(5_000m, m.Gross));
        // every month is "Netto normaler Monat"; the year's tax and ceilings differ a little from twelve of them, that rest lands in December
        Assert.All(months.Take(11), m => Assert.Equal(result.EstimatedCashNetMonthly, m.Net));
        AssertSums(profile);
    }

    [Fact]
    public void Thirteen_payments_put_the_13th_salary_into_november()
    {
        var profile = Profile(payments: 13);
        var months = MonthFigures.For(profile, 2026);
        var regular = Math.Round(60_000m / 13m, 2);

        Assert.Equal(regular, months[0].Gross);
        // November: the regular month, the 13th salary, and the cents the rounding left (the year's 60 000 stays exact)
        Assert.Equal(60_000m - months.Where((_, i) => i != 10).Sum(m => m.Gross), months[10].Gross);
        Assert.InRange(months[10].Gross, regular * 2, regular * 2 + 0.10m);
        Assert.True(months[10].Net > months[0].Net);
        AssertSums(profile);
    }

    [Fact]
    public void Fourteen_payments_put_the_14th_salary_into_june_and_the_13th_into_november()
    {
        var profile = Profile(payments: 14);
        var months = MonthFigures.For(profile, 2026);

        var regular = Math.Round(60_000m / 14m, 2);
        Assert.Equal(regular, months[0].Gross);
        Assert.Equal(regular * 2, months[5].Gross);
        Assert.InRange(months[10].Gross, regular * 2, regular * 2 + 0.10m);
        Assert.Equal(60_000m, months.Sum(m => m.Gross));
        AssertSums(profile);
    }

    [Fact]
    public void A_bonus_goes_into_its_month_and_can_be_moved()
    {
        var profile = Profile(bonus: 6_000m);
        var march = MonthFigures.For(profile, 2026);
        Assert.Equal(5_000m + 6_000m, march[2].Gross);
        Assert.Equal(5_000m, march[3].Gross);

        var moved = profile with { BonusMonth = 12 };
        var december = MonthFigures.For(moved, 2026);
        Assert.Equal(5_000m + 6_000m, december[11].Gross);
        Assert.Equal(5_000m, december[2].Gross);
        AssertSums(profile);
        AssertSums(moved);
    }

    [Fact]
    public void A_one_off_payment_goes_into_july()
    {
        var profile = Profile() with { OneOffPayments = [new OneOffPaymentInput("Prämie", 3_000m, Month: 7)] };
        var months = MonthFigures.For(profile, 2026);

        Assert.Equal(5_000m + 3_000m, months[6].Gross);
        Assert.Equal(5_000m, months[5].Gross);
        Assert.True(months[6].Net > months[5].Net);
        AssertSums(profile);
    }

    [Fact]
    public void Employment_from_1_September_leaves_eight_months_empty()
    {
        var profile = Profile() with { EmploymentStart = new DateOnly(2026, 9, 1) };
        var months = MonthFigures.For(profile, 2026);

        Assert.All(months.Take(8), m => { Assert.Equal(0m, m.Gross); Assert.Equal(0m, m.Net); });
        Assert.All(months.Skip(8), m => Assert.Equal(5_000m, m.Gross));
        AssertSums(profile);
    }

    [Fact]
    public void A_month_entered_mid_month_gets_its_fraction_as_the_engine_counts_it()
    {
        // entry on the 16th: 15 of 30 days
        var profile = Profile() with { EmploymentStart = new DateOnly(2026, 9, 16) };
        var months = MonthFigures.For(profile, 2026);
        var result = GermanCompensationCalculator.Calculate(profile with { TaxYear = 2026 });

        Assert.Equal(2_500m, months[8].Gross);
        Assert.Equal(5_000m, months[9].Gross);
        Assert.Equal(3.5m, result.MonthsEmployedInYear);
        AssertSums(profile);
    }

    [Fact]
    public void Employment_ending_in_the_year_and_a_bonus_still_add_up_exactly()
    {
        var profile = Profile(payments: 13, bonus: 4_000m) with
        {
            EmploymentStart = new DateOnly(2026, 2, 10),
            EmploymentEnd = new DateOnly(2026, 10, 20),
            OneOffPayments = [new OneOffPaymentInput("Prämie", 1_234.56m, Month: 5)]
        };
        var months = MonthFigures.For(profile, 2026);

        Assert.Equal(0m, months[0].Gross);
        Assert.Equal(0m, months[11].Net + months[11].Gross);
        AssertSums(profile);
    }

    [Theory]
    [InlineData(2018)]
    [InlineData(2024)]
    [InlineData(2026)]
    [InlineData(2030)]
    public void Sums_are_exact_in_every_year(int year) => AssertSums(Profile(payments: 14, bonus: 5_555.55m), year);

    [Fact]
    public void Old_json_without_the_month_fields_stays_valid_and_gives_the_defaults()
    {
        var json = "{\"name\":\"Alt\",\"annualGross\":60000,\"salaryPaymentsPerYear\":13,\"taxClass\":1,\"stateCode\":\"BW\"}";
        var profile = System.Text.Json.JsonSerializer.Deserialize<CompensationProfileInput>(json, ProfileHistory.JsonOptions)!;

        Assert.Null(profile.ThirteenthSalaryMonth);
        Assert.True(MonthFigures.For(profile, 2026)[10].Gross > MonthFigures.For(profile, 2026)[9].Gross);
        AssertSums(profile);
    }

    // Finding 9 (b). Employment ends 2026-06-30 with 12 payments: months 7-12 are outside it. The cents the rounding
    // leaves go to the last PAID month (June), never to December. Gross 60.001 / 12 = 5.000,0833 -> months of 5.000,08,
    // 6 x = 30.000,48 against the half year's 30.000,50: a rest of 0,02 that used to land in December.
    // Fails without the fix: Math.Max(lastPaid, 11) was always 11, so December got the rest.
    [Fact]
    public void The_rounding_rest_stays_in_the_last_paid_month()
    {
        for (var gross = 60_001m; gross <= 60_011m; gross++)
        {
            var profile = Profile() with { AnnualGross = gross, EmploymentEnd = new DateOnly(2026, 6, 30) };
            var months = MonthFigures.For(profile, 2026);
            var result = GermanCompensationCalculator.Calculate(profile with { TaxYear = 2026 });

            Assert.All(months.Skip(6), m => Assert.Equal(0m, m.Gross));
            Assert.All(months.Skip(6), m => Assert.Equal(0m, m.Net));
            Assert.Equal(result.CashGrossAnnual, months.Sum(m => m.Gross));
            Assert.Equal(result.EstimatedCashNetAnnual, months.Sum(m => m.Net));
        }
    }

    // Finding 9 (a). A year without rules runs on the nearest seeded year; the caller can ask which.
    [Fact]
    public void RulesYear_tells_which_year_s_rules_ran()
    {
        Assert.Equal(2026, MonthFigures.RulesYear(2026));
        Assert.Equal(TaxYearTable.LastYear, MonthFigures.RulesYear(2030));
        Assert.Equal(TaxYearTable.FirstYear, MonthFigures.RulesYear(2010));
    }

    // Finding 13: one count of the employed months. 2026-09-16 start: September 15/30, then 3 whole months.
    [Fact]
    public void The_month_fractions_add_up_to_the_months_the_calculator_counts()
    {
        var profile = Profile() with { EmploymentStart = new DateOnly(2026, 9, 16) };
        var fractions = GermanCompensationCalculator.MonthFractions(profile, 2026);

        Assert.Equal(0.5m, fractions[8]);
        Assert.Equal(
            GermanCompensationCalculator.Calculate(profile with { TaxYear = 2026 }).MonthsEmployedInYear,
            fractions.Sum());
    }
}
