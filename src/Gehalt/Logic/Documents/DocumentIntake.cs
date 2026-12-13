using Base.Accounts;
using Base.Core;
using Base.Data;
using Npgsql;

namespace Gehalt.Documents;

/// <summary>
/// A file becomes a document: the one door of upload (<c>AddDocument</c>, <see cref="UploadObserver"/>) and, later, of the search in Paperless (2c). It takes the transaction of the caller and never opens one (SVC-01).
/// The base file must be the person's own (somebody else's id is "not found") and a pdf, jpeg, png or webp by its first bytes (FILE-02); the same content (SHA-256) for the same person is refused with the existing document in <c>fields.existing</c>.
/// The audit row <c>document.uploaded</c> names the kind and the source, never the file name or a value.
/// </summary>
public sealed class DocumentIntake(AppAudit audit, TimeProvider time)
{
    public static readonly IReadOnlySet<string> Types = new HashSet<string> { "application/pdf", "image/jpeg", "image/png", "image/webp" };

    public async ValueTask<Result<Guid>> AddAsync(SqlTx tx, Guid userId, Guid fileId, string kind, string source, long? paperlessId, CancellationToken ct)
    {
        if (!DocumentKind.Known.Contains(kind)) return Error.Invalid("document.kind", "This kind of document is not read yet.");
        var files = await tx.QueryAsync(FileStore.ReadSql, FileStore.ReadRow, ct, fileId, userId);       // the owner is in the statement: somebody else's file does not exist here
        if (files.Count == 0) return Error.NotFound();
        var file = files[0];
        if (!Types.Contains(file.MediaType)) return Error.Invalid("document.type", "Only PDF, JPEG, PNG and WEBP files can be read.");

        var same = await tx.QueryAsync("select id from documents where user_id = $1 and (sha256 = $2 or ($3::bigint is not null and paperless_id = $3)) limit 1", static r => r.GetGuid(0), ct, userId, file.Sha256, paperlessId);
        if (same.Count == 1) return Duplicate(same[0]);

        var id = Ids.New();
        try
        {
            await tx.ExecAsync("""
                insert into documents (id, user_id, file_id, sha256, kind, source, paperless_id, status, created_at)
                values ($1, $2, $3, $4, $5, $6, $7, 'pending', $8)
                """, ct, id, userId, file.Id, file.Sha256, kind, source, paperlessId, time.GetUtcNow());
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { return Error.Conflict("document.duplicate", "This document is already there."); }
        await audit.AddAsync(tx, userId, "document.uploaded", id, new Dictionary<string, string> { ["kind"] = kind, ["source"] = source }, ct);
        return id;
    }

    private static Error Duplicate(Guid existing) => new(ErrorKind.Conflict, "document.duplicate", "This document is already there.", new Dictionary<string, string> { ["existing"] = existing.ToString() });
}
