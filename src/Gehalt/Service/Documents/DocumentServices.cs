using Base.Accounts;
using Base.Core;
using Base.Service;

namespace Gehalt.Documents;

/// <summary>
/// Makes a document of a file the person has stored (the base's file part, <c>POST /files/upload</c>): the file must be theirs (somebody else's id is "not found") and a pdf, jpeg, png or webp. The same content again is refused with the first document in <c>fields.existing</c>.
/// The new document is <c>pending</c> until it is read. The audit row <c>document.uploaded</c> holds the kind and the source.
/// </summary>
[ServiceEndpoint("POST", "/api/documents")]
[NoTool("milestone 2 has no AI tools for documents; a file is the person's own")]
public sealed class AddDocument(DocumentIntake intake) : Service<NewDocument, Guid>
{
    public override ServiceInfo Info => new(Op.Write, "documents.write");

    protected override Error? Validate(NewDocument input) => input.Check().Error;

    protected override async ValueTask<Result<Guid>> Run(Call<NewDocument> c) => await intake.AddAsync(c.Tx, c.UserId, c.In.FileId, c.In.Kind, "upload", null, c.Ct);
}

/// <summary>The person's documents, newest first (at most 200), by status and kind if asked. The rows carry no draft.</summary>
[ServiceEndpoint("GET", "/api/documents")]
[NoTool("milestone 2 has no AI tools for documents")]
public sealed class ListDocuments : Service<DocumentQuery, IReadOnlyList<DocumentRow>>
{
    public override ServiceInfo Info => new(Op.Read, "documents.read");

    protected override Error? Validate(DocumentQuery input) => input.Check().Error;

    protected override async ValueTask<Result<IReadOnlyList<DocumentRow>>> Run(Call<DocumentQuery> c) =>
        await c.Sql.QueryAsync(DocumentRows.ListSql, DocumentRows.Read, c.Ct, c.UserId, c.In.Status, c.In.Kind);
}

/// <summary>One document of the person with its draft and the id of its file. The id of somebody else's is "not found".</summary>
[ServiceEndpoint("GET", "/api/documents/{id}")]
[NoTool("milestone 2 has no AI tools for documents")]
public sealed class ReadDocument : Service<DocumentRef, DocumentView>
{
    public override ServiceInfo Info => new(Op.Read, "documents.read");

    protected override async ValueTask<Result<DocumentView>> Run(Call<DocumentRef> c)
    {
        var rows = await c.Sql.QueryAsync(DocumentRows.ReadSql, DocumentRows.ReadView, c.Ct, c.In.Id, c.UserId);
        return rows.Count == 1 ? rows[0] : Error.NotFound();
    }
}

/// <summary>The person sets a document aside: the row stays (so the same document is not found again) but it is no longer waiting. A committed or dismissed document cannot be dismissed.</summary>
[ServiceEndpoint("POST", "/api/documents/{id}/dismiss")]
[NoTool("milestone 2 has no AI tools for documents")]
public sealed class DismissDocument(AppAudit audit) : Service<DocumentRef, None>
{
    public override ServiceInfo Info => new(Op.Write, "documents.write");

    protected override async ValueTask<Result<None>> Run(Call<DocumentRef> c)
    {
        var rows = await c.Tx.QueryAsync("select kind from documents where id = $1 and user_id = $2 for update", static r => r.GetString(0), c.Ct, c.In.Id, c.UserId);
        if (rows.Count == 0) return Error.NotFound();
        if (await c.Tx.ExecAsync("update documents set status = 'dismissed' where id = $1 and user_id = $2 and status in ('pending', 'reading', 'needs_review', 'failed')", c.Ct, c.In.Id, c.UserId) != 1)
            return Error.Conflict("document.not_dismissable", "The document is committed or dismissed already.");
        await audit.AddAsync(c.Tx, c.UserId, "document.dismissed", c.In.Id, new Dictionary<string, string> { ["kind"] = rows[0] }, c.Ct);
        return new None();
    }
}

/// <summary>Deletes a document of the person and its file (the base's file part removes the bytes a day later). A payslip or contract state made from it stays, without the link. Dangerous, so it is never freed.</summary>
[ServiceEndpoint("DELETE", "/api/documents/{id}")]
[NoTool("milestone 2 has no AI tools for documents")]
public sealed class DeleteDocument(AppAudit audit, TimeProvider time) : Service<DocumentRef, None>
{
    public override ServiceInfo Info => new(Op.Write, "documents.write") { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<DocumentRef> c)
    {
        var rows = await c.Tx.QueryAsync("delete from documents where id = $1 and user_id = $2 returning file_id, kind", static r => (File: r.GetGuid(0), Kind: r.GetString(1)), c.Ct, c.In.Id, c.UserId);
        if (rows.Count == 0) return Error.NotFound();
        await FileStore.DeleteAsync(c.Tx, c.UserId, rows[0].File, time.GetUtcNow(), c.Ct);
        await audit.AddAsync(c.Tx, c.UserId, "document.deleted", c.In.Id, new Dictionary<string, string> { ["kind"] = rows[0].Kind }, c.Ct);
        return new None();
    }
}
