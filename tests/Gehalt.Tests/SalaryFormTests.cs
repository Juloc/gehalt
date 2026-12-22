using Gehalt.Salary;

namespace Gehalt.Tests;

public class SalaryFormTests
{
    [Theory]
    [InlineData("5700", 5700)]
    [InlineData("5.700", 5700)]
    [InlineData("5,700", 5700)]
    [InlineData("5.700,50 €", 5700.50)]
    [InlineData("5,700.50", 5700.50)]
    [InlineData("5700,5", 5700.5)]
    [InlineData("2,9", 2.9)]
    [InlineData("1.234.567", 1234567)]
    public void An_amount_is_read_as_typed(string text, double expected)
    {
        Assert.True(SalaryFields.TryMoney(text, out var value));
        Assert.Equal((decimal)expected, value);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("-5")]
    [InlineData("1e6")]
    public void Words_and_signs_are_no_amount(string text) => Assert.False(SalaryFields.TryMoney(text, out _));
}
