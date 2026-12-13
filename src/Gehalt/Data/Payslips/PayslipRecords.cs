using Base.Core;
using Gehalt.Documents;
using Npgsql;

namespace Gehalt.Payslips;

/// <summary>A confirmed payslip. <c>Period</c> is the first of the month. Amounts are euros with two decimals.</summary>
public sealed record PayslipRow(
    Guid Id, DateOnly Period, decimal Gross, decimal Net, decimal Payout, decimal WageTax, decimal Solidarity, decimal ChurchTax, decimal PensionIns, decimal UnemploymentIns, decimal HealthIns,
    decimal CareIns, decimal CompanyCarBenefit, decimal BavEmployee, decimal BavEmployer, decimal Bonus, string? Note, Guid? DocumentId, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <summary>
/// A payslip to store. Any day of <c>Period</c> names its month. <c>Replace</c>: a payslip of that month that exists is replaced in place; without it that is a conflict (<c>payslip.exists</c>, with the id of the existing one in <c>fields.existing</c>).
/// It checks itself (FORM-02).
/// </summary>
public sealed record PayslipInput(
    DateOnly Period, decimal Gross, decimal Net, decimal Payout, decimal WageTax = 0m, decimal Solidarity = 0m, decimal ChurchTax = 0m, decimal PensionIns = 0m, decimal UnemploymentIns = 0m,
    decimal HealthIns = 0m, decimal CareIns = 0m, decimal CompanyCarBenefit = 0m, decimal BavEmployee = 0m, decimal BavEmployer = 0m, decimal Bonus = 0m, string? Note = null, bool Replace = false)
{
    public const decimal Max = 1_000_000m;

    /// <summary>The input with the month turned into its first day, the amounts rounded to cents and the note cleaned; what is wrong is in the validator, every wrong field at once.</summary>
    public (PayslipInput Clean, Validator Check) Normalize()
    {
        var v = new Validator();
        if (Period.Year is < 1990 or > 2200) v.Fail("period", Validator.OutOfRange);
        decimal Pos(string field, decimal x) { if (x is < 0m or > Max) v.Fail(field, Validator.OutOfRange); return Math.Round(x, 2, MidpointRounding.AwayFromZero); }
        decimal Any(string field, decimal x) { if (x is < -Max or > Max) v.Fail(field, Validator.OutOfRange); return Math.Round(x, 2, MidpointRounding.AwayFromZero); }
        var note = v.OptionalText("note", Note, 1000, multiline: true);
        var clean = this with
        {
            Period = new DateOnly(Math.Clamp(Period.Year, 1, 9999), Period.Month, 1),
            Gross = Pos("gross", Gross), Net = Pos("net", Net), Payout = Pos("payout", Payout),
            WageTax = Any("wageTax", WageTax), Solidarity = Any("solidarity", Solidarity), ChurchTax = Any("churchTax", ChurchTax), PensionIns = Any("pensionIns", PensionIns),
            UnemploymentIns = Any("unemploymentIns", UnemploymentIns), HealthIns = Any("healthIns", HealthIns), CareIns = Any("careIns", CareIns), CompanyCarBenefit = Any("companyCarBenefit", CompanyCarBenefit),
            BavEmployee = Any("bavEmployee", BavEmployee), BavEmployer = Any("bavEmployer", BavEmployer), Bonus = Any("bonus", Bonus), Note = string.IsNullOrWhiteSpace(note) ? null : note,
        };
        return (clean, v);
    }

    /// <summary>The input a payslip draft makes: the month, gross and net must be there (the payout is the net when missing, the rest is 0); what is missing is reported by field.</summary>
    public static (PayslipInput? Input, Validator Check) FromDraft(PayslipDraft? d, bool replace)
    {
        var v = new Validator();
        if (d?.Period is null) v.Fail("period", Validator.Required);
        if (d?.Gross is null) v.Fail("gross", Validator.Required);
        if (d?.Net is null) v.Fail("net", Validator.Required);
        if (!v.Ok) return (null, v);
        return (new PayslipInput(d!.Period!.Value, d.Gross!.Value, d.Net!.Value, d.Payout ?? d.Net.Value, d.WageTax ?? 0m, d.Solidarity ?? 0m, d.ChurchTax ?? 0m, d.PensionIns ?? 0m, d.UnemploymentIns ?? 0m,
            d.HealthIns ?? 0m, d.CareIns ?? 0m, d.CompanyCarBenefit ?? 0m, d.BavEmployee ?? 0m, d.BavEmployer ?? 0m, d.Bonus ?? 0m, d.Note, replace), v);
    }
}

/// <summary>The change of one payslip; <c>Id</c> comes from the address. The month may move, but not onto the month of another payslip.</summary>
public sealed record PayslipChange(
    Guid Id, DateOnly Period, decimal Gross, decimal Net, decimal Payout, decimal WageTax = 0m, decimal Solidarity = 0m, decimal ChurchTax = 0m, decimal PensionIns = 0m, decimal UnemploymentIns = 0m,
    decimal HealthIns = 0m, decimal CareIns = 0m, decimal CompanyCarBenefit = 0m, decimal BavEmployee = 0m, decimal BavEmployer = 0m, decimal Bonus = 0m, string? Note = null)
{
    public PayslipInput AsInput() => new(Period, Gross, Net, Payout, WageTax, Solidarity, ChurchTax, PensionIns, UnemploymentIns, HealthIns, CareIns, CompanyCarBenefit, BavEmployee, BavEmployer, Bonus, Note);
}

public sealed record PayslipRef(Guid Id);

/// <summary>The year to list (the first of January to the end of December).</summary>
public sealed record PayslipsQuery(int Year = 0)
{
    public Validator Check()
    {
        var v = new Validator();
        v.Int("year", Year, 1990, 2200);
        return v;
    }
}

/// <summary>Why the payout of a payslip differs from the one of the month before: the rows (see <c>NetChange</c>) and the month they are measured against. Without a payslip before: no rows and no month.</summary>
public sealed record NetChangeView(DateOnly? Against, decimal Total, IReadOnlyList<Gehalt.Engine.NetChangeRow> Rows);

internal static class PayslipRows
{
    public const string Columns = "id, period, gross, net, payout, wage_tax, solidarity, church_tax, pension_ins, unemployment_ins, health_ins, care_ins, company_car_benefit, bav_employee, bav_employer, bonus, note, document_id, created_at, updated_at";

    public static PayslipRow Read(NpgsqlDataReader r) => new(
        r.GetGuid(0), r.GetFieldValue<DateOnly>(1), r.GetDecimal(2), r.GetDecimal(3), r.GetDecimal(4), r.GetDecimal(5), r.GetDecimal(6), r.GetDecimal(7), r.GetDecimal(8), r.GetDecimal(9), r.GetDecimal(10),
        r.GetDecimal(11), r.GetDecimal(12), r.GetDecimal(13), r.GetDecimal(14), r.GetDecimal(15), r.IsDBNull(16) ? null : r.GetString(16), r.IsDBNull(17) ? null : r.GetGuid(17),
        r.GetFieldValue<DateTimeOffset>(18), r.GetFieldValue<DateTimeOffset>(19));

    public const string YearSql = "select " + Columns + " from payslips where user_id = $1 and period >= $2 and period < $3 order by period";

    public const string AllSql = "select " + Columns + " from payslips where user_id = $1 order by period";

    public const string OneSql = "select " + Columns + " from payslips where id = $1 and user_id = $2";

    public static Gehalt.Engine.PayslipFigures Figures(PayslipRow p) => new(p.Period, p.Gross, p.Net, p.Payout, p.WageTax, p.Solidarity, p.ChurchTax, p.PensionIns, p.UnemploymentIns, p.HealthIns, p.CareIns,
        p.CompanyCarBenefit, p.BavEmployee, p.BavEmployer, p.Bonus);
}
