namespace Gehalt.Engine.Tests;

public sealed class NextSalaryTests
{
    // 2026-12-11 is a Friday; 2026-12-15 a Tuesday.
    [Fact]
    public void Before_the_pay_day_it_is_this_month() =>
        Assert.Equal(new DateOnly(2026, 12, 15), NextSalary.After(new DateOnly(2026, 12, 11), 15));

    [Fact]
    public void On_the_pay_day_it_is_today() =>
        Assert.Equal(new DateOnly(2026, 12, 15), NextSalary.After(new DateOnly(2026, 12, 15), 15));

    [Fact]
    public void After_the_pay_day_it_is_next_month() =>
        Assert.Equal(new DateOnly(2027, 1, 15), NextSalary.After(new DateOnly(2026, 12, 16), 15));

    [Fact]
    public void The_31st_in_February_is_the_last_day_of_February() =>
        // 2028 is a leap year: 2028-02-29 is a Tuesday
        Assert.Equal(new DateOnly(2028, 2, 29), NextSalary.After(new DateOnly(2028, 2, 10), 31));

    [Fact]
    public void The_31st_in_a_non_leap_February_moves_from_Sunday_the_28th_to_the_26th() =>
        // Jan 31 2027 is a Sunday (-> Friday the 29th, over); Feb 28 2027 is a Sunday -> Friday the 26th
        Assert.Equal(new DateOnly(2027, 2, 26), NextSalary.After(new DateOnly(2027, 1, 31), 31));

    [Fact]
    public void A_Sunday_moves_to_the_Friday_before() =>
        // 2026-12-27 is a Sunday
        Assert.Equal(new DateOnly(2026, 12, 25), NextSalary.After(new DateOnly(2026, 12, 11), 27));

    [Fact]
    public void A_Saturday_moves_to_the_Friday_before() =>
        // 2026-12-26 is a Saturday
        Assert.Equal(new DateOnly(2026, 12, 25), NextSalary.After(new DateOnly(2026, 12, 11), 26));

    [Fact]
    public void When_the_moved_date_has_passed_it_is_next_month() =>
        // pay day 27 is Sunday 2026-12-27 -> Friday the 25th; on Saturday the 26th it is over
        Assert.Equal(new DateOnly(2027, 1, 27), NextSalary.After(new DateOnly(2026, 12, 26), 27));

    // Pay day 1 with 1 August 2027 on a Sunday: August's date moves to Friday 30 July. On Saturday 31 July that date has
    // passed too, so the answer is 1 September 2027 (a Wednesday). Fails without the fix: it returned 2027-07-30, before today.
    [Fact]
    public void A_date_moved_back_into_the_past_is_skipped() =>
        Assert.Equal(new DateOnly(2027, 9, 1), NextSalary.After(new DateOnly(2027, 7, 31), 1));

    [Fact]
    public void A_date_moved_back_to_today_counts_as_not_passed() =>
        Assert.Equal(new DateOnly(2027, 7, 30), NextSalary.After(new DateOnly(2027, 7, 30), 1));

    [Fact]
    public void A_pay_day_outside_1_to_31_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => NextSalary.After(new DateOnly(2026, 12, 11), 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => NextSalary.After(new DateOnly(2026, 12, 11), 32));
    }
}
