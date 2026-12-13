using Base.Core;
using Base.Data;
using Gehalt.Contracts;
using Gehalt.Payslips;

namespace Gehalt.Documents;

/// <summary>
/// The commit of a reviewed document, in the one transaction of the caller (SVC-01): the payslip or the contract state is written with its <c>document_id</c> and the document becomes <c>committed</c>, or nothing is.
/// The payslip month rule holds: a month that has a payslip is <c>payslip.exists</c> without <c>Replace</c>; with it the row is updated in place. The draft is checked like any input first, every wrong field at once.
/// The audit rows are the one of the record and <c>document.committed</c> (the kind only).
/// </summary>
public sealed class DocumentCommit(PayslipWriter payslips, ContractWriter contracts, AppAudit audit, TimeProvider time)
{
    public async ValueTask<Result<Guid>> CommitAsync(SqlTx tx, Guid userId, Guid documentId, bool replace, CancellationToken ct)
    {
        // the row is locked: two commits of one document cannot both pass
        var rows = await tx.QueryAsync("select kind, status, draft::text from documents where id = $1 and user_id = $2 for update", static r => (Kind: r.GetString(0), Status: r.GetString(1), Draft: r.IsDBNull(2) ? null : r.GetString(2)), ct, documentId, userId);
        if (rows.Count == 0) return Error.NotFound();
        var (kind, status, json) = rows[0];
        if (status != DocumentStatus.NeedsReview) return Error.Conflict("document.not_reviewable", "The document is not waiting for a review.");
        var draft = DocumentJson.Read(json);
        if (draft is null) return Error.Invalid("document.no_draft", "The document has no draft yet.");

        Result<Guid> saved;
        if (kind == DocumentKind.Payslip)
        {
            var (input, missing) = PayslipInput.FromDraft(draft.Payslip, replace);
            if (input is null) return missing.Error!;
            var (clean, check) = input.Normalize();
            if (check.Error is { } bad) return bad;
            saved = await payslips.SaveAsync(tx, userId, clean, documentId, ct);
        }
        else if (kind == DocumentKind.Contract)
        {
            var (input, missing) = ContractStateInput.FromDraft(draft.Contract);
            if (input is null) return missing.Error!;
            var (clean, check) = input.Normalize();
            if (check.Error is { } bad) return bad;
            saved = await contracts.SaveAsync(tx, userId, clean, replace, documentId, ct);
        }
        else return Error.Invalid("document.kind", "This kind of document is not committed here.");
        if (!saved.Ok) return saved.Error!;

        await tx.ExecAsync("update documents set status = 'committed', committed_at = $3 where id = $1 and user_id = $2", ct, documentId, userId, time.GetUtcNow());
        await audit.AddAsync(tx, userId, "document.committed", documentId, new Dictionary<string, string> { ["kind"] = kind }, ct);
        return saved.Value;
    }
}
