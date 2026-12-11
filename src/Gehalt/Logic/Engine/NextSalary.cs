namespace Gehalt.Engine;

public static class NextSalary
{
    /// <summary>
    /// The next pay date: day <paramref name="payDay"/> of this month if it has not passed, else of the next month. A day
    /// past the end of the month is the month's last day; a Saturday or Sunday moves to the Friday before. A pay date today
    /// counts as not passed. Public holidays are not known: a holiday is not moved.
    /// </summary>
    public static DateOnly After(DateOnly today, int payDay)
    {
        if (payDay is < 1 or > 31) throw new ArgumentOutOfRangeException(nameof(payDay));
        var thisMonth = PayDate(today.Year, today.Month, payDay);
        if (thisMonth >= today) return thisMonth;
        var next = new DateOnly(today.Year, today.Month, 1).AddMonths(1);
        return PayDate(next.Year, next.Month, payDay);
    }

    private static DateOnly PayDate(int year, int month, int payDay)
    {
        var date = new DateOnly(year, month, Math.Min(payDay, DateTime.DaysInMonth(year, month)));
        return date.DayOfWeek switch
        {
            DayOfWeek.Saturday => date.AddDays(-1),
            DayOfWeek.Sunday => date.AddDays(-2),
            _ => date
        };
    }
}
