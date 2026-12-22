using System.Globalization;
using Base.Ui;
using Gehalt.Engine;

namespace Gehalt.Salary;

/// <summary>
/// The fields of a salary as three cards ("Gehalt", "Steuer und Kasse", "Extras"), inside a form of the caller: the entry of a change uses them and the calculator will. The names are those of <see cref="SalaryFields"/>.
/// </summary>
public static class SalaryFieldCards
{
    private static string N(int v) => v.ToString(CultureInfo.InvariantCulture);

    public static IComponent Salary(FormState form, CompensationProfileInput p, int payDay) => new Later(s =>
    {
        var payments = SalaryFields.PaymentsOf(p);
        return new Card("sal.card_salary",
            new FormControl(SalaryFields.GrossName, "sal.gross_month", form, start: p.AnnualGross == 0m ? "" : s.Field(Math.Round(p.AnnualGross / payments, 2, MidpointRounding.AwayFromZero))).Hints(inputmode: "decimal").Required(),
            new FormSelect(SalaryFields.PaymentsName, "sal.payments", form, [.. new[] { 12, 13, 14 }.Select(n => new Choice(N(n), "", Text: N(n)))], N(payments)),
            new FormControl(SalaryFields.BonusName, "sal.bonus", form, start: s.Field(p.AnnualBonus)).Hints(inputmode: "decimal"),
            new FormSelect(SalaryFields.PayDayName, "sal.payday", form, [.. Enumerable.Range(1, 31).Select(d => new Choice(N(d), "", Text: s.T("sal.payday_day", ("n", N(d)))))], N(payDay)));
    });

    public static IComponent Tax(FormState form, CompensationProfileInput p, int year) => new Later(s =>
    {
        var children = Math.Max(10, p.ChildrenUnder25);
        var average = TaxYearTable.Get(year).AverageHealthAdditionalRate * 100m;
        return new Card("sal.card_tax",
            new FormSelect(SalaryFields.TaxClassName, "sal.tax_class", form, [.. new[] { "I", "II", "III", "IV", "V", "VI" }.Select((r, i) => new Choice(N(i + 1), "", Text: r))], N(p.TaxClass)),
            new FormSelect(SalaryFields.StateName, "sal.state", form,
                [.. SalaryFields.States.Select(c => new Choice(c, "", Text: s.T("sal.state." + c.ToLowerInvariant()))).OrderBy(c => c.Text, StringComparer.Ordinal)], p.StateCode.Trim().ToUpperInvariant()),
            new FormSelect(SalaryFields.ChildrenName, "sal.children", form,
                [.. Enumerable.Range(0, children + 1).Select(n => new Choice(N(n), "", Text: n == 0 ? s.T("sal.none") : N(n)))], N(p.ChildrenUnder25)),
            new FormControl(SalaryFields.HealthName, "sal.health_rate", form, start: p.HealthInsuranceAdditionalRatePercent is { } r ? s.Field(r) : "").Hints(inputmode: "decimal")
                .Hint("sal.health_average", ("year", N(year)), ("rate", s.Field(average))),
            new FormSwitch(SalaryFields.ChurchName, "sal.church", form, p.ChurchTax));
    });

    public static IComponent Extras(FormState form, CompensationProfileInput p) => new Later(s => new Card("sal.card_extras",
        new FormControl(SalaryFields.PensionName, "sal.pension_month", form, start: s.Field(p.OccupationalPension?.EmployeeContributionMonthly ?? 0m)).Hints(inputmode: "decimal"),
        new FormControl(SalaryFields.PensionEmployerName, "sal.pension_employer", form, start: s.Field(p.OccupationalPension?.EmployerContributionMonthly ?? 0m)).Hints(inputmode: "decimal")));
}
