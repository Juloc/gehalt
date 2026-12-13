using Base.Core;
using Base.Data;
using Base.Service;
using Gehalt.Contracts;
using Npgsql;

namespace Gehalt.Documents;

/// <summary>
/// The writes of contract states that more than one service makes (the contract doors and the commit of a document). Two states of one kind do not hold from the same day (<c>contract_state.exists</c>, the existing id in <c>fields.existing</c>);
/// the commit may replace one in place. It takes the transaction of the caller (SVC-01). The audit rows name the action and the row, never an amount.
/// </summary>
public sealed class ContractWriter(AppAudit audit, TimeProvider time)
{
    private const string Assign = """
        valid_from = $3, kind = $4, gross_monthly = $5, employer = $6, weekly_hours = $7, vacation_days = $8, company_car = $9, bav_employer_share = $10, notice_period = $11, position = $12,
        extras = $13::jsonb, note = $14, document_id = coalesce($15, document_id), updated_at = $16
        """;

    private static object?[] Values(ContractStateInput s, Guid? documentId, DateTimeOffset now) =>
        [s.ValidFrom, s.Kind, s.GrossMonthly, s.Employer, s.WeeklyHours, s.VacationDays, s.CompanyCar, s.BavEmployerShare, s.NoticePeriod, s.Position, ContractRows.ExtrasJson(s), s.Note, documentId, now];

    private static Error Exists(Guid existing) => new(ErrorKind.Conflict, "contract_state.exists", "There is a state of this kind from this day already.", new Dictionary<string, string> { ["existing"] = existing.ToString() });

    /// <summary>Adds a state, or (with <paramref name="replace"/>) replaces the one of the same day and kind in place. <paramref name="s"/> is the normalised input.</summary>
    public async ValueTask<Result<Guid>> SaveAsync(SqlTx tx, Guid userId, ContractStateInput s, bool replace, Guid? documentId, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var existing = await tx.QueryAsync("select id from contract_states where user_id = $1 and valid_from = $2 and kind = $3", static r => r.GetGuid(0), ct, userId, s.ValidFrom, s.Kind);
        if (existing.Count == 1)
        {
            if (!replace) return Exists(existing[0]);
            await tx.ExecAsync($"update contract_states set {Assign} where id = $1 and user_id = $2", ct, [existing[0], userId, .. Values(s, documentId, now)]);
            await audit.AddAsync(tx, userId, "contract_state.updated", existing[0], null, ct);
            return existing[0];
        }
        var id = Ids.New();
        try
        {
            await tx.ExecAsync("""
                insert into contract_states (id, user_id, valid_from, kind, gross_monthly, employer, weekly_hours, vacation_days, company_car, bav_employer_share, notice_period, position, extras, note, document_id, created_at, updated_at)
                values ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13::jsonb, $14, $15, $16, $16)
                """, ct, [id, userId, .. Values(s, documentId, now)]);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { return Error.Conflict("contract_state.exists", "There is a state of this kind from this day already."); }
        await audit.AddAsync(tx, userId, "contract_state.added", id, null, ct);
        return id;
    }

    public async ValueTask<Result<None>> UpdateAsync(SqlTx tx, Guid userId, Guid id, ContractStateInput s, CancellationToken ct)
    {
        var mine = await tx.QueryAsync("select id from contract_states where id = $1 and user_id = $2", static r => r.GetGuid(0), ct, id, userId);
        if (mine.Count == 0) return Error.NotFound();
        var other = await tx.QueryAsync("select id from contract_states where user_id = $1 and valid_from = $2 and kind = $3 and id <> $4", static r => r.GetGuid(0), ct, userId, s.ValidFrom, s.Kind, id);
        if (other.Count == 1) return Exists(other[0]);
        try { await tx.ExecAsync($"update contract_states set {Assign} where id = $1 and user_id = $2", ct, [id, userId, .. Values(s, null, time.GetUtcNow())]); }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { return Error.Conflict("contract_state.exists", "There is a state of this kind from this day already."); }
        await audit.AddAsync(tx, userId, "contract_state.updated", id, null, ct);
        return new None();
    }

    public async ValueTask<Result<None>> DeleteAsync(SqlTx tx, Guid userId, Guid id, CancellationToken ct)
    {
        if (await tx.ExecAsync("delete from contract_states where id = $1 and user_id = $2", ct, id, userId) != 1) return Error.NotFound();
        await audit.AddAsync(tx, userId, "contract_state.deleted", id, null, ct);
        return new None();
    }
}
