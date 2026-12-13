using System.Security.Cryptography;
using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Web.Files;
using Base.Web.Settings;
using Npgsql;

namespace Gehalt;

/// <summary>
/// Keeps bytes the SERVER has (a file taken from a Paperless) as a file of a person in the base's file part, in the order of the upload door (<c>FileDoors.UploadAsync</c>): size against the limit, a temporary file, the type by its first bytes, the SHA-256,
/// the move into place, the row with the quota checked under the lock of the person (<see cref="FileStore.InsertAsync"/>) and, when the row is refused, the bytes removed again; then each <see cref="IFileObserver"/>.
/// Stopgap until the base has <c>Files.SaveAsync</c> (the request of Belege, C-14): when it has, switch to it and remove this one. The file belongs to <paramref name="userId"/>, who must be the person the work is done for (DATA-03).
/// </summary>
public sealed class ServerFileSave(NpgsqlDataSource db, FileDisk disk, SettingsStore settings, TimeProvider time, IEnumerable<IFileObserver> observers, ILogger<ServerFileSave> log)
{
    public const string Empty = "save.empty", TooLarge = "files.too_large";

    public async Task<Result<StoredFile>> SaveAsync(Guid userId, string ownerKey, string name, ReadOnlyMemory<byte> bytes, CancellationToken ct)
    {
        if (!FileRules.OwnerKeyOk(ownerKey)) return Error.Invalid("invalid", "The owner key is not valid.");
        if (bytes.Length == 0) return Error.Invalid(Empty, "The file is empty.");
        var instance = await settings.GetInstanceAsync(ct);
        var (max, quota) = FileLimits.Of(instance.Select(s => (s.Key, s.Value)));
        // the limit first: a file that is too large is never written
        if (bytes.Length > max) return new Error(ErrorKind.TooLarge, TooLarge, "The file is larger than allowed.");

        var id = Guid.NewGuid();
        string? tempPath = null;
        var placed = false;
        try
        {
            await using (var temp = disk.NewTemp(out tempPath))
            {
                await temp.WriteAsync(bytes, ct);
                await temp.FlushAsync(ct);
            }
            var head = bytes.Span[..Math.Min(bytes.Length, FileKinds.HeadBytes)];
            var draft = new FileDraft(id, ownerKey, FileNames.Clean(name), FileKinds.Served(FileKinds.Sniff(head)), "", bytes.Length, SHA256.HashData(bytes.Span));
            disk.Place(tempPath, id);
            placed = true;
            tempPath = null;

            var now = time.GetUtcNow();
            string? refused;
            await using (var tx = await SqlTx.BeginAsync(db, ct))
            {
                refused = await FileStore.InsertAsync(tx, userId, draft, quota, now, ct);
                if (refused is null) await tx.CommitAsync(ct);       // a refusal leaves the transaction to roll back when it is disposed
            }
            if (refused is not null)
            {
                disk.Delete(id);
                placed = false;
                return new Error(ErrorKind.Conflict, refused, refused == SaveFile.Quota ? "The space is used up." : "Too many files.");
            }
            placed = false;       // stored: from here on the sweep and the purge own the bytes
            var stored = new StoredFile(id, userId, ownerKey, draft.Name, draft.MediaType, draft.DeclaredType, draft.Size, draft.Sha256, now);
            foreach (var observer in observers)
            {
                try { await observer.SavedAsync(stored, disk.PathOf(id), ct); }
                catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "A file observer failed for a stored file; the file stays."); }
            }
            return stored;
        }
        finally
        {
            if (tempPath is not null) FileDisk.DeleteTemp(tempPath);
            if (placed) disk.Delete(id);       // an exception between the move and the row
        }
    }
}
