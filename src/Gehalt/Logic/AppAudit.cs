using System.Text.Json;
using Base.Core;
using Base.Data;

namespace Gehalt;

/// <summary>
/// What changes something important, one row in <c>app_audit</c> (ARCHITECTURE 9). It is written inside the transaction of the change (<c>c.Tx</c>), so a change without its row, or a row without its change, cannot happen.
/// The detail names plain facts such as a kind or a count: never a secret and never an amount, which is why it takes text values only.
/// Stopgap like Finanzen's <c>AppAuditStore</c>: the base has no app audit yet (C-14); when it has, switch to the base's part and remove this one.
/// </summary>
public sealed class AppAudit(TimeProvider time)
{
    public ValueTask<int> AddAsync(SqlTx tx, Guid userId, string action, Guid? subject, IReadOnlyDictionary<string, string>? detail, CancellationToken ct) =>
        tx.ExecAsync("insert into app_audit (id, user_id, at, action, subject, detail) values ($1, $2, $3, $4, $5, $6::jsonb)", ct,
            Ids.New(), userId, time.GetUtcNow(), action, subject, JsonSerializer.Serialize(detail ?? new Dictionary<string, string>()));
}
