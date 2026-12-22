using System.Globalization;
using Base.Core;
using Gehalt.Engine;

namespace Gehalt.Salary;

/// <summary>
/// The fields of the salary form as they were typed (the calculator page will use the same ones). <see cref="Apply"/> puts them over the profile they stand on: everything the engine knows and the form does not
/// show stays as it was, and a value that was not changed keeps every decimal it had.
/// </summary>
public sealed record SalaryFields(string MonthlyGross, string Payments, string Bonus, string PayDay, string TaxClass, string State, string Children, string HealthRate, bool ChurchTax, string Pension, string PensionEmployer)
{
    public const string GrossName = "annualGross", PaymentsName = "salaryPaymentsPerYear", BonusName = "annualBonus", PayDayName = "payDay", TaxClassName = "taxClass", StateName = "stateCode",
        ChildrenName = "childrenUnder25", HealthName = "healthInsuranceAdditionalRatePercent", ChurchName = "churchTax", PensionName = "pensionEmployee", PensionEmployerName = "pensionEmployer";

    public static readonly string[] States = ["BW", "BY", "BE", "BB", "HB", "HH", "HE", "MV", "NI", "NW", "RP", "SL", "SN", "ST", "SH", "TH"];

    public static int PaymentsOf(CompensationProfileInput p) => p.SalaryPaymentsPerYear is >= 12 and <= 14 ? p.SalaryPaymentsPerYear : 12;

    /// <summary>"5700", "5.700", "5.700,50" and "5,700.50" are all read: with both marks the last one is the decimal mark; one mark alone before exactly three digits groups thousands.</summary>
    public static bool TryMoney(string? text, out decimal value)
    {
        value = 0m;
        var s = (text ?? "").Replace("€", "").Replace(" ", "").Replace(" ", "").Trim();
        if (s.Length == 0) return true;
        var mark = Math.Max(s.LastIndexOf(','), s.LastIndexOf('.'));
        if (mark >= 0)
        {
            var other = s[mark] == ',' ? '.' : ',';
            var grouping = !s.Contains(other) && (s.IndexOf(s[mark]) != mark || s.Length - mark - 1 == 3);
            s = grouping
                ? s.Replace(",", "").Replace(".", "")
                : s[..mark].Replace(",", "").Replace(".", "") + "." + s[(mark + 1)..];
        }

        return s.Length <= 12 && decimal.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
    }

    public (CompensationProfileInput Profile, int PayDay, Dictionary<string, string> Errors) Apply(CompensationProfileInput before)
    {
        var errors = new Dictionary<string, string>();
        decimal Money(string name, string text, decimal max, bool required = false)
        {
            if (required && string.IsNullOrWhiteSpace(text)) { errors[name] = Validator.Required; return 0m; }
            if (!TryMoney(text, out var v)) errors[name] = Validator.NotValid;
            else if (v > max) errors[name] = Validator.OutOfRange;
            return v;
        }

        int Number(string name, string text, int min, int max)
        {
            if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var v) || v < min || v > max) errors[name] = Validator.OutOfRange;
            return v;
        }

        // unchanged when the typed value is the shown one, which has two decimals at most
        static decimal Keep(decimal typed, decimal stored) => Math.Round(stored, 2, MidpointRounding.AwayFromZero) == typed ? stored : typed;

        var payments = Number(PaymentsName, Payments, 12, 14);
        var monthly = Money(GrossName, MonthlyGross, 1_000_000m, required: true);
        var was = PaymentsOf(before);
        var annual = payments == was && Math.Round(before.AnnualGross / was, 2, MidpointRounding.AwayFromZero) == monthly ? before.AnnualGross : monthly * payments;
        var bonus = Money(BonusName, Bonus, 10_000_000m);
        var pension = Money(PensionName, Pension, 100_000m);
        var employer = Money(PensionEmployerName, PensionEmployer, 100_000m);
        // a rate is never a thousand: "2,900" is 2.9
        decimal? rate = null;
        if (!string.IsNullOrWhiteSpace(HealthRate))
        {
            if (decimal.TryParse(HealthRate.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var r) && r <= 10m)
                rate = before.HealthInsuranceAdditionalRatePercent is { } old ? Keep(r, old) : r;
            else errors[HealthName] = Validator.OutOfRange;
        }

        var state = States.Contains(State) ? State : before.StateCode;
        var bav = before.OccupationalPension;
        if (bav is not null || pension != 0m || employer != 0m)
        {
            bav ??= new OccupationalPensionInput();
            bav = bav with { EmployeeContributionMonthly = Keep(pension, bav.EmployeeContributionMonthly), EmployerContributionMonthly = Keep(employer, bav.EmployerContributionMonthly) };
        }

        var profile = before with
        {
            AnnualGross = annual,
            SalaryPaymentsPerYear = payments,
            AnnualBonus = Keep(bonus, before.AnnualBonus),
            TaxClass = Number(TaxClassName, TaxClass, 1, 6),
            StateCode = state,
            ChildrenUnder25 = Number(ChildrenName, Children, 0, 20),
            HealthInsuranceAdditionalRatePercent = rate,
            ChurchTax = ChurchTax,
            OccupationalPension = bav,
        };
        return (profile, Number(PayDayName, PayDay, 1, 31), errors);
    }
}
