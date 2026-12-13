using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Service;
using Gehalt.Integrations.Paperless;
using Npgsql;

namespace Gehalt.Paperless;

// The connection of a person to their Paperless (ARCHITECTURE 5), slice 2b of milestone 2. Every statement names the person (DATA-03); the token is sealed (SecretBox, bound to the row) and is in no answer, no log and no audit row.
// The services that call the Paperless are Op.Execute: a call to another server must not sit inside an open transaction or hold a connection of the request, so they are exempt from the trip budget (PERF-01) and own their statements.

/// <summary>The connection of the person: address, what they look for, the last run and its error code, and whether a token is stored. Never the token. Without a connection <c>connected</c> is false and the query holds the defaults for a form.</summary>
[ServiceEndpoint("GET", "/api/paperless")]
[NoTool("the connection holds a secret")]
public sealed class ReadPaperless(SecretBox box) : Service<None, PaperlessConnectionView>
{
    public override ServiceInfo Info => new(Op.Read, "documents.read");

    protected override async ValueTask<Result<PaperlessConnectionView>> Run(Call<None> c)
    {
        var rows = await c.Sql.QueryAsync(PaperlessConnections.ReadSql, PaperlessConnections.ReadRow, c.Ct, c.UserId);
        if (rows.Count == 0) return new PaperlessConnectionView(false, "", PaperlessPatterns.Default, null, null, false);
        var row = rows[0];
        return new PaperlessConnectionView(true, row.BaseUrl, PaperlessPatterns.FromJson(row.Query), row.LastRunAt, row.LastError, box.Open(PaperlessConnections.Table, PaperlessConnections.TokenColumn, c.UserId, row.TokenSealed) is not null);
    }
}

/// <summary>
/// Saves the connection: the address is checked and the connection is tested before anything is stored (a wrong token or an address that is not allowed stores nothing). No token keeps the stored one, but only for the same address: a token is never sent to an address
/// the person has not tested it with. The audit row <c>paperless.connected</c> holds only whether it was new.
/// </summary>
[ServiceEndpoint("PUT", "/api/paperless")]
[NoTool("the connection holds a secret")]
public sealed class ConnectPaperless(NpgsqlDataSource db, SecretBox box, IPaperlessSource source, TimeProvider time, AppAudit audit) : Service<ConnectPaperlessInput, None>
{
    public const string TokenRequired = "paperless.token_required";

    public override ServiceInfo Info => new(Op.Execute, "documents.write");

    protected override Error? Validate(ConnectPaperlessInput input) => input.Check().Error;

    protected override async ValueTask<Result<None>> Run(Call<ConnectPaperlessInput> c)
    {
        var address = PaperlessAddress.Normalize(c.In.Address)!;
        var existing = (await db.QueryAsync(PaperlessConnections.ReadSql, PaperlessConnections.ReadRow, c.Ct, c.UserId)).FirstOrDefault();
        var token = c.In.CleanToken;
        if (token is null)
        {
            // no token: the stored one, for the address it was stored with
            if (existing is null || PaperlessAddress.Normalize(existing.BaseUrl) != address) return Error.Invalid(TokenRequired, "A token is needed for this address.");
            token = PaperlessConnections.TargetOf(box, c.UserId, existing)?.Token;
            if (token is null) return Error.Invalid(TokenRequired, "A token is needed for this address.");
        }
        var tested = await source.TestAsync(new PaperlessTarget(address, token), c.Ct);
        if (!tested.Ok) return tested.Error!;

        await using var tx = await SqlTx.BeginAsync(db, c.Ct);
        await tx.ExecAsync(PaperlessConnections.UpsertSql, c.Ct, c.UserId, address.AbsoluteUri, PaperlessConnections.Seal(box, c.UserId, token), c.In.Query.Clean().ToJson(), time.GetUtcNow());
        await audit.AddAsync(tx, c.UserId, "paperless.connected", c.UserId, new Dictionary<string, string> { ["change"] = existing is null ? "created" : "updated" }, c.Ct);
        await tx.CommitAsync(c.Ct);
        c.Wrote();
        return new None();
    }
}

/// <summary>Removes the connection and its token. The documents that were taken over from it stay: each has its own copy of the file. Another person's connection is never touched (the statement names the caller).</summary>
[ServiceEndpoint("DELETE", "/api/paperless")]
[NoTool("removing a connection is the person's own step")]
public sealed class RemovePaperless(AppAudit audit) : Service<None, None>
{
    public override ServiceInfo Info => new(Op.Write, "documents.write") { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<None> c)
    {
        if (await c.Tx.ExecAsync(PaperlessConnections.DeleteSql, c.Ct, c.UserId) != 1) return Error.NotFound("paperless.not_connected", "There is no connection.");
        await audit.AddAsync(c.Tx, c.UserId, "paperless.removed", c.UserId, null, c.Ct);
        return new None();
    }
}

/// <summary>Opens the stored connection of the caller for the services that call the Paperless.</summary>
internal static class PaperlessCalls
{
    public static async ValueTask<Result<(PaperlessConnections.Row Row, PaperlessTarget Target)>> OpenAsync(NpgsqlDataSource db, SecretBox box, Guid userId, CancellationToken ct)
    {
        var row = (await db.QueryAsync(PaperlessConnections.ReadSql, PaperlessConnections.ReadRow, ct, userId)).FirstOrDefault();
        if (row is null) return Error.NotFound("paperless.not_connected", "There is no connection.");
        if (PaperlessConnections.TargetOf(box, userId, row) is not { } target) return Error.Invalid(ConnectPaperless.TokenRequired, "A token is needed for this address.");
        return (row, target);
    }
}

/// <summary>Tests the stored connection: one small request. The answer is the version the server names, or the code of what went wrong.</summary>
[ServiceEndpoint("POST", "/api/paperless/test")]
[NoTool("the connection holds a secret")]
public sealed class TestPaperless(NpgsqlDataSource db, SecretBox box, IPaperlessSource source) : Service<None, PaperlessTestAnswer>
{
    public override ServiceInfo Info => new(Op.Execute, "documents.read");

    protected override async ValueTask<Result<PaperlessTestAnswer>> Run(Call<None> c)
    {
        var open = await PaperlessCalls.OpenAsync(db, box, c.UserId, c.Ct);
        if (!open.Ok) return open.Error!;
        var tested = await source.TestAsync(open.Value.Target, c.Ct);
        return tested.Ok ? new PaperlessTestAnswer(tested.Value.ServerVersion) : tested.Error!;
    }
}

/// <summary>The first 20 finds of the stored query, so a person sees what would be taken over; nothing is stored. Types that match neither pattern are never listed (no match is no filter, and no filter would show everything).</summary>
[ServiceEndpoint("GET", "/api/paperless/preview")]
[NoTool("the connection holds a secret")]
public sealed class PreviewPaperless(NpgsqlDataSource db, SecretBox box, IPaperlessSource source) : Service<None, PaperlessPreview>
{
    public const int Size = 20;

    public override ServiceInfo Info => new(Op.Execute, "documents.read");

    protected override async ValueTask<Result<PaperlessPreview>> Run(Call<None> c)
    {
        var open = await PaperlessCalls.OpenAsync(db, box, c.UserId, c.Ct);
        if (!open.Ok) return open.Error!;
        var (row, target) = open.Value;
        var query = PaperlessPatterns.FromJson(row.Query);
        var names = await source.NamesAsync(target, PaperlessNameKind.DocumentTypes, c.Ct);
        if (!names.Ok) return names.Error!;
        var payslip = PaperlessPatterns.Match(query.PayslipTypes, names.Value);
        var contract = PaperlessPatterns.Match(query.ContractTypes, names.Value).Where(id => !payslip.Contains(id)).ToList();
        var types = payslip.Concat(contract).ToList();
        if (types.Count == 0) return new PaperlessPreview([], 0, 0);
        var page = await source.ListAsync(target, new PaperlessQuery(query.Text, types, PageSize: Size), 1, c.Ct);
        if (!page.Ok) return page.Error!;
        var finds = page.Value.Items.Take(Size).Select(d => new PaperlessFind(d.Id, d.Title, d.Created, d.DocumentType is { } t && payslip.Contains(t) ? "payslip" : "contract")).ToList();
        return new PaperlessPreview(finds, page.Value.Count, types.Count);
    }
}

/// <summary>The names of one kind in the person's Paperless (correspondents, document types, tags, custom fields), for pickers.</summary>
[ServiceEndpoint("GET", "/api/paperless/names")]
[NoTool("the connection holds a secret")]
public sealed class PaperlessNames(NpgsqlDataSource db, SecretBox box, IPaperlessSource source) : Service<PaperlessNamesInput, IReadOnlyList<PaperlessName>>
{
    public override ServiceInfo Info => new(Op.Execute, "documents.read");

    protected override Error? Validate(PaperlessNamesInput input)
    {
        var v = new Validator();
        if (PaperlessNamesInput.KindOf(input.Kind) is null) v.Fail("kind", Validator.NotValid);
        return v.Error;
    }

    protected override async ValueTask<Result<IReadOnlyList<PaperlessName>>> Run(Call<PaperlessNamesInput> c)
    {
        var open = await PaperlessCalls.OpenAsync(db, box, c.UserId, c.Ct);
        if (!open.Ok) return open.Error!;
        return await source.NamesAsync(open.Value.Target, PaperlessNamesInput.KindOf(c.In.Kind)!.Value, c.Ct);
    }
}
