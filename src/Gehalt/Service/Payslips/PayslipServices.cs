using Base.Core;
using Base.Service;
using Gehalt.Documents;
using Gehalt.Engine;

namespace Gehalt.Payslips;

/// <summary>The person's payslips of one year, oldest month first. Every statement names the owner (DATA-03).</summary>
[ServiceEndpoint("GET", "/api/payslips")]
[NoTool("milestone 2 has no AI tools for the salary data")]
public sealed class ListPayslips : Service<PayslipsQuery, IReadOnlyList<PayslipRow>>
{
    public override ServiceInfo Info => new(Op.Read, "salary.read");

    protected override Error? Validate(PayslipsQuery input) => input.Check().Error;

    protected override async ValueTask<Result<IReadOnlyList<PayslipRow>>> Run(Call<PayslipsQuery> c) =>
        await c.Sql.QueryAsync(PayslipRows.YearSql, PayslipRows.Read, c.Ct, c.UserId, new DateOnly(c.In.Year, 1, 1), new DateOnly(c.In.Year + 1, 1, 1));
}

/// <summary>
/// Adds the payslip of a month. There is one per person and month: a second one is <c>payslip.exists</c> (the existing id in <c>fields.existing</c>) unless <c>replace</c> is set, then the row is updated in place.
/// The audit row <c>payslip.added</c> or <c>payslip.replaced</c> names the row, never an amount.
/// </summary>
[ServiceEndpoint("POST", "/api/payslips")]
[NoTool("milestone 2 has no AI tools for the salary data")]
public sealed class AddPayslip(PayslipWriter writer) : Service<PayslipInput, Guid>
{
    public override ServiceInfo Info => new(Op.Write, "salary.write");

    protected override Error? Validate(PayslipInput input) => input.Normalize().Check.Error;

    protected override async ValueTask<Result<Guid>> Run(Call<PayslipInput> c) => await writer.SaveAsync(c.Tx, c.UserId, c.In.Normalize().Clean, null, c.Ct);
}

/// <summary>Changes one payslip of the person; the id of somebody else's is "not found" and changes nothing. The month may move, but not onto the month of another payslip.</summary>
[ServiceEndpoint("PUT", "/api/payslips/{id}")]
[NoTool("milestone 2 has no AI tools for the salary data")]
public sealed class UpdatePayslip(PayslipWriter writer) : Service<PayslipChange, None>
{
    public override ServiceInfo Info => new(Op.Write, "salary.write");

    protected override Error? Validate(PayslipChange input) => input.AsInput().Normalize().Check.Error;

    protected override async ValueTask<Result<None>> Run(Call<PayslipChange> c) => await writer.UpdateAsync(c.Tx, c.UserId, c.In.Id, c.In.AsInput().Normalize().Clean, c.Ct);
}

/// <summary>Deletes one payslip of the person. Dangerous, so it is never freed.</summary>
[ServiceEndpoint("DELETE", "/api/payslips/{id}")]
[NoTool("milestone 2 has no AI tools for the salary data")]
public sealed class DeletePayslip(PayslipWriter writer) : Service<PayslipRef, None>
{
    public override ServiceInfo Info => new(Op.Write, "salary.write") { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<PayslipRef> c) => await writer.DeleteAsync(c.Tx, c.UserId, c.In.Id, c.Ct);
}

/// <summary>
/// Why the payout of a payslip is not the payout of the month before (the calendar month before): the rows of <see cref="NetChange"/>, largest first, adding up to the change to the cent. Without a payslip of the month before the answer is empty.
/// </summary>
[ServiceEndpoint("GET", "/api/payslips/{id}/change")]
[NoTool("milestone 2 has no AI tools for the salary data")]
public sealed class ExplainNetChange : Service<PayslipRef, NetChangeView>
{
    public override ServiceInfo Info => new(Op.Read, "salary.read");

    protected override async ValueTask<Result<NetChangeView>> Run(Call<PayslipRef> c)
    {
        // the payslip and the one of the month before in one statement (both rows name the owner)
        var rows2 = await c.Sql.QueryAsync("select " + PayslipRows.Columns + """
             from payslips p where p.user_id = $1 and (p.id = $2 or p.period = (select (q.period - interval '1 month')::date from payslips q where q.id = $2 and q.user_id = $1))
            """, PayslipRows.Read, c.Ct, c.UserId, c.In.Id);
        if (rows2.Find(p => p.Id == c.In.Id) is not { } current) return Error.NotFound();
        var before = rows2.Where(p => p.Id != c.In.Id).ToList();
        if (before.Count == 0) return new NetChangeView(null, 0m, []);
        var (total, rows) = NetChange.Explain(PayslipRows.Figures(before[0]), PayslipRows.Figures(current));
        return new NetChangeView(before[0].Period, total, rows);
    }
}
