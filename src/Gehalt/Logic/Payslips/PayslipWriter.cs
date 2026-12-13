using Base.Core;
using Base.Data;
using Base.Service;
using Gehalt.Payslips;
using Npgsql;

namespace Gehalt.Documents;

/// <summary>
/// The writes of payslips that more than one service makes (the payslip doors and the commit of a document): one payslip per person and month (inventory salary 1; FullWorth let a second one in). It takes the transaction of the caller and never opens one (SVC-01).
/// A second payslip for a month is <c>payslip.exists</c> with the id of the existing one in <c>fields.existing</c>; with <c>Replace</c> the row is updated in place. The audit rows name the action and the row, never an amount.
/// </summary>
public sealed class PayslipWriter(AppAudit audit, TimeProvider time)
{
    private const string Assign = """
        period = $3, gross = $4, net = $5, payout = $6, wage_tax = $7, solidarity = $8, church_tax = $9, pension_ins = $10, unemployment_ins = $11, health_ins = $12, care_ins = $13,
        company_car_benefit = $14, bav_employee = $15, bav_employer = $16, bonus = $17, note = $18, document_id = coalesce($19, document_id), updated_at = $20
        """;

    private static object?[] Values(PayslipInput p, Guid? documentId, DateTimeOffset now) =>
        [p.Period, p.Gross, p.Net, p.Payout, p.WageTax, p.Solidarity, p.ChurchTax, p.PensionIns, p.UnemploymentIns, p.HealthIns, p.CareIns, p.CompanyCarBenefit, p.BavEmployee, p.BavEmployer, p.Bonus, p.Note, documentId, now];

    private static Error Exists(Guid existing) => new(ErrorKind.Conflict, "payslip.exists", "There is a payslip for this month already.", new Dictionary<string, string> { ["existing"] = existing.ToString() });

    /// <summary>Adds the payslip of a month, or (with <c>Replace</c>) replaces the one of that month in place. <paramref name="p"/> is the normalised input (first of the month).</summary>
    public async ValueTask<Result<Guid>> SaveAsync(SqlTx tx, Guid userId, PayslipInput p, Guid? documentId, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var existing = await tx.QueryAsync("select id from payslips where user_id = $1 and period = $2", static r => r.GetGuid(0), ct, userId, p.Period);
        if (existing.Count == 1)
        {
            if (!p.Replace) return Exists(existing[0]);
            await tx.ExecAsync($"update payslips set {Assign} where id = $1 and user_id = $2", ct, [existing[0], userId, .. Values(p, documentId, now)]);
            await audit.AddAsync(tx, userId, "payslip.replaced", existing[0], null, ct);
            return existing[0];
        }
        var id = Ids.New();
        try
        {
            await tx.ExecAsync($"""
                insert into payslips (id, user_id, period, gross, net, payout, wage_tax, solidarity, church_tax, pension_ins, unemployment_ins, health_ins, care_ins, company_car_benefit, bav_employee, bav_employer, bonus, note, document_id, created_at, updated_at)
                values ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15, $16, $17, $18, $19, $20, $20)
                """, ct, [id, userId, .. Values(p, documentId, now)]);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { return Error.Conflict("payslip.exists", "There is a payslip for this month already."); }
        await audit.AddAsync(tx, userId, "payslip.added", id, null, ct);
        return id;
    }

    /// <summary>Changes one payslip of the person; the month may move, but not onto the month of another payslip. The id of somebody else's is "not found".</summary>
    public async ValueTask<Result<None>> UpdateAsync(SqlTx tx, Guid userId, Guid id, PayslipInput p, CancellationToken ct)
    {
        var mine = await tx.QueryAsync("select id from payslips where id = $1 and user_id = $2", static r => r.GetGuid(0), ct, id, userId);
        if (mine.Count == 0) return Error.NotFound();
        var other = await tx.QueryAsync("select id from payslips where user_id = $1 and period = $2 and id <> $3", static r => r.GetGuid(0), ct, userId, p.Period, id);
        if (other.Count == 1) return Exists(other[0]);
        try { await tx.ExecAsync($"update payslips set {Assign} where id = $1 and user_id = $2", ct, [id, userId, .. Values(p, null, time.GetUtcNow())]); }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { return Error.Conflict("payslip.exists", "There is a payslip for this month already."); }
        await audit.AddAsync(tx, userId, "payslip.updated", id, null, ct);
        return new None();
    }

    public async ValueTask<Result<None>> DeleteAsync(SqlTx tx, Guid userId, Guid id, CancellationToken ct)
    {
        if (await tx.ExecAsync("delete from payslips where id = $1 and user_id = $2", ct, id, userId) != 1) return Error.NotFound();
        await audit.AddAsync(tx, userId, "payslip.deleted", id, null, ct);
        return new None();
    }
}
