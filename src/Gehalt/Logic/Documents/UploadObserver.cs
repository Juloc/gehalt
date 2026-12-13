using Base.Accounts;
using Base.Data;
using Base.Service;
using Base.Web.Files;
using Npgsql;

namespace Gehalt.Documents;

/// <summary>
/// The upload path (<c>POST /files/upload</c> with the owner key <c>gehaltdoc:payslip</c> or <c>gehaltdoc:contract</c>): a saved file with such a key goes through <see cref="DocumentIntake"/> in a transaction of its own, after the file is stored.
/// A refusal (a type that is not read, a duplicate, a person who may not write documents) deletes the new file again and is logged with the code only, never a name or a value; the base logs a fault of an observer and keeps the file.
/// </summary>
public sealed class UploadObserver(DataSources data, DocumentIntake intake, Permissions permissions, TimeProvider time, ILogger<UploadObserver> log) : IFileObserver
{
    public const string PayslipKey = "gehaltdoc:payslip", ContractKey = "gehaltdoc:contract";

    // The file is stored already, so the work ends even when the request is cancelled: no file stays without its document (review finding 8).
    public async ValueTask SavedAsync(StoredFile file, string path, CancellationToken requestCt)
    {
        var ct = CancellationToken.None;
        var kind = file.OwnerKey switch { PayslipKey => DocumentKind.Payslip, ContractKey => DocumentKind.Contract, _ => null };
        if (kind is null) return;
        await using var tx = await SqlTx.BeginAsync(data.Write, ct);
        var roles = await tx.QueryAsync("select roles from users where id = $1", static r => r.GetFieldValue<string[]>(0), ct, file.UserId);
        var may = roles.Count == 1 && roles[0].Any(role => permissions.Has(role, "documents.write"));
        var added = may ? await intake.AddAsync(tx, file.UserId, file.Id, kind, "upload", null, ct) : default;
        if (may && added.Ok)
        {
            await tx.CommitAsync(ct);
            return;
        }
        await tx.RollbackAsync();
        await using var undo = await SqlTx.BeginAsync(data.Write, ct);
        await FileStore.DeleteAsync(undo, file.UserId, file.Id, time.GetUtcNow(), ct);
        await undo.CommitAsync(ct);
        log.LogInformation("An uploaded document was refused ({Code}); its file was deleted.", may ? added.Error!.Code : "forbidden");
    }

    public ValueTask RemovedAsync(Guid id, CancellationToken ct) => ValueTask.CompletedTask;
}
