using Base.Core;
using Base.Service;

namespace Gehalt.Documents;

/// <summary>
/// The person corrects the draft of a document that waits for a review. Every field whose value differs from the draft before is now <c>manual</c> with confidence 1; the server sets the provenance, never the client. Only in <c>needs_review</c>.
/// The audit row <c>document.reviewed</c> holds the kind, never a value.
/// </summary>
[ServiceEndpoint("PUT", "/api/documents/{id}/draft")]
[NoTool("milestone 2 has no AI tools for documents")]
public sealed class ReviewDocument(AppAudit audit) : Service<ReviewInput, None>
{
    public override ServiceInfo Info => new(Op.Write, "documents.write");

    // Every part that was sent is checked, not only the first one (review finding 3): the draft column never holds an unchecked part.
    protected override Error? Validate(ReviewInput input) => input switch
    {
        { Payslip: null, Contract: null } => new Error(ErrorKind.Invalid, "invalid", "The draft is missing.", new Dictionary<string, string> { ["payslip"] = Validator.Required, ["contract"] = Validator.Required }),
        _ => (input.Payslip is { } p ? DraftChecks.Check(p).Error : null) ?? (input.Contract is { } k ? DraftChecks.Check(k).Error : null),
    };

    protected override async ValueTask<Result<None>> Run(Call<ReviewInput> c)
    {
        var rows = await c.Tx.QueryAsync("select kind, status, draft::text from documents where id = $1 and user_id = $2 for update", static r => (Kind: r.GetString(0), Status: r.GetString(1), Draft: r.IsDBNull(2) ? null : r.GetString(2)), c.Ct, c.In.Id, c.UserId);
        if (rows.Count == 0) return Error.NotFound();
        var (kind, status, json) = rows[0];
        if (status != DocumentStatus.NeedsReview) return Error.Conflict("document.not_reviewable", "The document is not waiting for a review.");
        var before = DocumentJson.Read(json) ?? new DocumentDraft(kind);
        object? was, now;
        if (kind == DocumentKind.Payslip) { if (c.In.Payslip is null) return Missing("payslip"); was = before.Payslip; now = c.In.Payslip; }
        else if (kind == DocumentKind.Contract) { if (c.In.Contract is null) return Missing("contract"); was = before.Contract; now = c.In.Contract; }
        else return Error.Invalid("document.kind", "This kind of document is not reviewed here.");

        var fields = new Dictionary<string, FieldSource>(before.Fields ?? new Dictionary<string, FieldSource>());
        foreach (var name in DocumentJson.Changed(was, now)) fields[name] = new FieldSource("manual", 1m);
        var after = before with { Kind = kind, Payslip = kind == DocumentKind.Payslip ? c.In.Payslip : null, Contract = kind == DocumentKind.Contract ? c.In.Contract : null, Fields = fields };
        await c.Tx.ExecAsync("update documents set draft = $3::jsonb where id = $1 and user_id = $2", c.Ct, c.In.Id, c.UserId, DocumentJson.Write(after));
        await audit.AddAsync(c.Tx, c.UserId, "document.reviewed", c.In.Id, new Dictionary<string, string> { ["kind"] = kind }, c.Ct);
        return new None();
    }

    private static Error Missing(string field) => new(ErrorKind.Invalid, "invalid", "The draft is missing.", new Dictionary<string, string> { [field] = Validator.Required });
}

/// <summary>
/// Commits a reviewed document into its payslip or contract state, in one transaction: the record with the document's id and the document as <c>committed</c>. The draft is checked like any input first. A month that has a payslip is
/// <c>payslip.exists</c> (the existing id in <c>fields.existing</c>) unless <c>replace</c> is set. The person needs the right to write salary data as well. Returns the id of the record.
/// </summary>
[ServiceEndpoint("POST", "/api/documents/{id}/commit")]
[NoTool("milestone 2 has no AI tools for documents; the person confirms what is committed")]
public sealed class CommitDocument(DocumentCommit commit, Permissions permissions) : Service<CommitInput, Guid>
{
    public override ServiceInfo Info => new(Op.Write, "documents.write");

    protected override async ValueTask<Result<Guid>> Run(Call<CommitInput> c) =>
        permissions.Has(c.Caller.Role, "salary.write") ? await commit.CommitAsync(c.Tx, c.UserId, c.In.Id, c.In.Replace, c.Ct) : Error.Forbidden();
}
