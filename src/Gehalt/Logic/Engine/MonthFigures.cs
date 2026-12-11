namespace Gehalt.Engine;

/// <summary>One month of a year: what was paid gross and what was left net.</summary>
public sealed record MonthFigure(int Month, decimal Gross, decimal Net);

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
    public static IReadOnlyList<MonthFigure> For(CompensationProfileInput profile, int year)
    {
        var input = profile with { TaxYear = year };
        var result = GermanCompensationCalculator.Calculate(input);
        var fractions = MonthFractions(input, year);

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

        if (payments >= 13) special[MonthIndex(input.ThirteenthSalaryMonth, 11)] += Round(monthlyGross * share);
        if (payments >= 14) special[MonthIndex(input.FourteenthSalaryMonth, 6)] += Round(monthlyGross * share);
        if (input.AnnualBonus > 0m) special[MonthIndex(input.BonusMonth, 3)] += Round(input.AnnualBonus * share);
        var oneOffTotal = 0m;
        foreach (var payment in input.OneOffPayments ?? [])
        {
            var amount = Math.Max(0m, payment.Amount);
            special[payment.Month is >= 1 and <= 12 ? payment.Month - 1 : 11] += Round(amount);
            oneOffTotal += amount;
        }

        // gross: the rounding rest goes to the last special month, or the last paid month
        var targetGross = result.CashGrossAnnual + Round(oneOffTotal);
        var grossRest = targetGross - regularGross.Sum() - special.Sum();
        var lastSpecial = Array.FindLastIndex(special, x => x != 0m);
        var lastPaid = Array.FindLastIndex(fractions, x => x > 0m);
        (lastSpecial >= 0 ? special : regularGross)[lastSpecial >= 0 ? lastSpecial : Math.Max(lastPaid, 11)] += grossRest;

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
            regularNet[Math.Max(lastPaid, 11)] += netRest;
        }

        return Enumerable.Range(0, 12)
            .Select(m => new MonthFigure(m + 1, regularGross[m] + special[m], regularNet[m] + specialNet[m]))
            .ToArray();
    }

    private static int MonthIndex(int? month, int fallback) => Math.Clamp(month ?? fallback, 1, 12) - 1;

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>How much of each month the employment covers: 1 for a whole month, a fraction of 30 days for a part (same count as the calculator).</summary>
    private static decimal[] MonthFractions(CompensationProfileInput input, int year)
    {
        var fractions = new decimal[12];
        if (input.EmploymentStart is null && input.EmploymentEnd is null)
        {
            Array.Fill(fractions, 1m);
            return fractions;
        }

        var yearStart = new DateOnly(year, 1, 1);
        var yearEnd = new DateOnly(year, 12, 31);
        var from = input.EmploymentStart is { } start && start > yearStart ? start : yearStart;
        var to = input.EmploymentEnd is { } end && end < yearEnd ? end : yearEnd;
        if (to < from) return fractions;

        for (var month = 1; month <= 12; month++)
        {
            var monthStart = new DateOnly(year, month, 1);
            var monthEnd = new DateOnly(year, month, DateTime.DaysInMonth(year, month));
            var first = from > monthStart ? from : monthStart;
            var last = to < monthEnd ? to : monthEnd;
            if (last < first) continue;
            var firstDay = Math.Min(first.Day, 30);
            var lastDay = last == monthEnd ? 30 : Math.Min(last.Day, 30);
            var days = Math.Clamp(lastDay - firstDay + 1, 0, 30);
            fractions[month - 1] = days == 30 ? 1m : days / 30m;
        }
        return fractions;
    }
}
