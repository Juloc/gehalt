namespace Gehalt.Engine;

/// <summary>One line of the explanation: a field and how much it moved the payout (<c>Delta</c>, signed, in euros).</summary>
public sealed record NetChangeRow(string Field, decimal Delta);

/// <summary>
/// Why the payout of a payslip (what reaches the account) is not the payout of the month before: gross, the deductions, each as the change of its effect on the payout, the largest first, and one <c>other</c> row (the rest: a deduction between net and payout, a rounding cent) so that the rows add up to the change of the payout to the cent.
/// A rise of gross counts positive, a rise of a deduction negative. The fields are codes: <c>gross</c>, <c>wage_tax</c>, <c>solidarity</c>, <c>church_tax</c>, <c>pension_ins</c>, <c>unemployment_ins</c>, <c>health_ins</c>, <c>care_ins</c>, <c>bav_employee</c>, <c>other</c>.
/// </summary>
public static class NetChange
{
    /// <summary>The change of the payout (payout now minus payout before) and the rows: only fields that changed, ordered by the size of the change (the largest first, ties by name), then <c>other</c> when something is left.</summary>
    public static (decimal Total, IReadOnlyList<NetChangeRow> Rows) Explain(PayslipFigures before, PayslipFigures now)
    {
        var total = now.Payout - before.Payout;
        var rows = new List<NetChangeRow>
        {
            new("gross", now.Gross - before.Gross),
            new("wage_tax", before.WageTax - now.WageTax),
            new("solidarity", before.Solidarity - now.Solidarity),
            new("church_tax", before.ChurchTax - now.ChurchTax),
            new("pension_ins", before.PensionInsurance - now.PensionInsurance),
            new("unemployment_ins", before.UnemploymentInsurance - now.UnemploymentInsurance),
            new("health_ins", before.HealthInsurance - now.HealthInsurance),
            new("care_ins", before.CareInsurance - now.CareInsurance),
            new("bav_employee", before.BavEmployee - now.BavEmployee),
        }.Where(r => r.Delta != 0m).OrderByDescending(r => Math.Abs(r.Delta)).ThenBy(r => r.Field, StringComparer.Ordinal).ToList();
        var rest = total - rows.Sum(r => r.Delta);
        if (rest != 0m) rows.Add(new("other", rest));
        return (total, rows);
    }
}
