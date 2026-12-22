namespace Gehalt.Engine;

/// <summary>
/// One month of a year: what was paid gross, what went off and what was left net. Gross minus <paramref name="Taxes"/>, <paramref name="SocialInsurance"/>, <paramref name="Pension"/> (the own part of the occupational
/// pension) and <paramref name="Other"/> (own cost of a company car or a benefit) is Net to the cent. The last four are the special payments inside the gross.
/// </summary>
public sealed record MonthFigure(int Month, decimal Gross, decimal Net, decimal Taxes, decimal SocialInsurance, decimal Pension, decimal Other,
    decimal Thirteenth, decimal Fourteenth, decimal Bonus, decimal OneOff);

/// <summary>
/// The twelve months of one year, from ONE <see cref="GermanCompensationCalculator.Calculate"/> of that year.
/// Rules (plan M1, slice 1a):
/// - A month outside EmploymentStart/EmploymentEnd is 0; a month entered or left mid-month gets its fraction
///   (30-day payroll month, the same count as MonthsEmployedInYear).
/// - Every paid month gets the regular monthly gross (AnnualGross / SalaryPaymentsPerYear) and EstimatedCashNetMonthly
///   ("Netto normaler Monat"), each times the month's fraction.
/// - Special payments go into their month: the 13th salary into ThirteenthSalaryMonth (default 11), the 14th into
///   FourteenthSalaryMonth (6), AnnualBonus into BonusMonth (3), a one-off into its Month (0 = no month: December).
///   The 13th, 14th and the bonus are pro-rata by the months employed, as the calculator counts them; they stay in their
///   month even when that month lies outside the employment (the sums have to hold).
/// - The net of the special payments is the rest: EstimatedCashNetAnnual minus the net of the regular months, split over
///   the special months in proportion to their gross. A cent left by rounding goes to the last special month.
///   Without a special month the rest goes to the last paid month (December if there is none).
/// - The 12 net add up to EstimatedCashNetAnnual and the 12 gross to the year's gross, to the cent. That gross is
///   CashGrossAnnual plus the one-off payments: the calculator's CashGrossAnnual does not contain the one-offs (its
///   net does), so the months do.
/// </summary>
public static class MonthFigures
{
    /// <summary>
    /// The year whose rules <see cref="For"/> really applies for <paramref name="year"/>: the same as the year for a
    /// year with rules of its own, the newest (or the first) seeded year otherwise (DECISIONS 4). A caller that wants
    /// to tell the person that 2030 ran on 2027 rules asks here.
    /// </summary>
    public static int RulesYear(int year) => TaxYearTable.Get(year).Year;

    public static IReadOnlyList<MonthFigure> For(CompensationProfileInput profile, int year)
    {
        var input = profile with { TaxYear = year };
        var result = GermanCompensationCalculator.Calculate(input);
        var fractions = GermanCompensationCalculator.MonthFractions(input, year);

        var payments = input.SalaryPaymentsPerYear is >= 12 and <= 14 ? input.SalaryPaymentsPerYear : 12;
        var monthlyGross = input.AnnualGross / payments;
        var share = result.MonthsEmployedInYear / 12m;

        var regularGross = new decimal[12];
        var regularNet = new decimal[12];
        var special = new decimal[12];
        for (var m = 0; m < 12; m++)
        {
            regularGross[m] = Round(monthlyGross * fractions[m]);
            regularNet[m] = Round(result.EstimatedCashNetMonthly * fractions[m]);
        }

        var thirteenth = new decimal[12];
        var fourteenth = new decimal[12];
        var bonus = new decimal[12];
        var oneOffs = new decimal[12];
        if (payments >= 13) thirteenth[MonthIndex(input.ThirteenthSalaryMonth, 11)] = Round(monthlyGross * share);
        if (payments >= 14) fourteenth[MonthIndex(input.FourteenthSalaryMonth, 6)] = Round(monthlyGross * share);
        if (input.AnnualBonus > 0m) bonus[MonthIndex(input.BonusMonth, 3)] = Round(input.AnnualBonus * share);
        for (var m = 0; m < 12; m++) special[m] = thirteenth[m] + fourteenth[m] + bonus[m];
        var oneOffTotal = 0m;
        foreach (var payment in input.OneOffPayments ?? [])
        {
            var amount = Math.Max(0m, payment.Amount);
            var index = payment.Month is >= 1 and <= 12 ? payment.Month - 1 : 11;
            special[index] += Round(amount);
            oneOffs[index] += Round(amount);
            oneOffTotal += amount;
        }

        // gross: the rounding rest goes to the last special month, or the last paid month
        var targetGross = result.CashGrossAnnual + Round(oneOffTotal);
        var grossRest = targetGross - regularGross.Sum() - special.Sum();
        var lastSpecial = Array.FindLastIndex(special, x => x != 0m);
        var lastPaid = Array.FindLastIndex(fractions, x => x > 0m);
        (lastSpecial >= 0 ? special : regularGross)[lastSpecial >= 0 ? lastSpecial : (lastPaid >= 0 ? lastPaid : 11)] += grossRest;

        // net: the special months share what the regular months did not take
        var specialNet = new decimal[12];
        var netRest = result.EstimatedCashNetAnnual - regularNet.Sum();
        var specialGross = special.Sum();
        if (lastSpecial >= 0 && specialGross != 0m)
        {
            for (var m = 0; m < 12; m++) specialNet[m] = Round(netRest * special[m] / specialGross);
            specialNet[lastSpecial] += netRest - specialNet.Sum();
        }
        else
        {
            regularNet[(lastPaid >= 0 ? lastPaid : 11)] += netRest;
        }

        // the deductions: a regular month's own, the rest of the year's on the special months (without one, on the last paid month), and the social insurance is what is left, so a month always adds up
        var regular = GermanCompensationCalculator.RegularMonthDeductions(input);
        var taxes = new decimal[12];
        var pension = new decimal[12];
        var other = new decimal[12];
        for (var m = 0; m < 12; m++)
        {
            taxes[m] = Round(regular.Taxes * fractions[m]);
            pension[m] = Round(regular.Pension * fractions[m]);
            other[m] = Round(regular.Other * fractions[m]);
        }

        var rest = lastPaid >= 0 ? lastPaid : 11;
        var taxRest = result.Taxes.EstimatedIncomeTaxAnnual + result.Taxes.EstimatedSolidaritySurchargeAnnual + result.Taxes.EstimatedChurchTaxAnnual - taxes.Sum();
        if (lastSpecial >= 0 && specialGross != 0m)
        {
            var given = 0m;
            for (var m = 0; m < 12; m++)
            {
                var part = m == lastSpecial ? 0m : Round(taxRest * special[m] / specialGross);
                taxes[m] += part;
                given += part;
            }
            taxes[lastSpecial] += taxRest - given;
        }
        else taxes[rest] += taxRest;
        pension[rest] += result.OccupationalPension.EmployeeContributionAnnual - pension.Sum();
        other[rest] += result.CompanyCar.EmployeeContributionAnnual + result.Benefits.Sum(b => b.EmployeeCostAnnual) - other.Sum();

        return Enumerable.Range(0, 12)
            .Select(m =>
            {
                var gross = regularGross[m] + special[m];
                var net = regularNet[m] + specialNet[m];
                return new MonthFigure(m + 1, gross, net, taxes[m], gross - taxes[m] - pension[m] - other[m] - net, pension[m], other[m], thirteenth[m], fourteenth[m], bonus[m], oneOffs[m]);
            })
            .ToArray();
    }

    private static int MonthIndex(int? month, int fallback) => Math.Clamp(month ?? fallback, 1, 12) - 1;

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
