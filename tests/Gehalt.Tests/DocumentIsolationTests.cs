using System.Net;
using System.Text.Json;

namespace Gehalt.Tests;

/// <summary>
/// DATA-03 for milestone 2: Ben gets "not found" (or an empty answer for a list) for everything of Anna, on every door of the documents, the payslips and the contract states, and what he writes on her ids changes nothing of hers.
/// He cannot make a document of her file either (her file id is "not found" for him). Afterwards Anna's rows are read from the database again and are the same. A new door turns <see cref="Every_door_is_covered"/> red until it is covered here too.
/// </summary>
public class DocumentIsolationTests(SalaryApp app) : IClassFixture<SalaryApp>
{
    private static readonly string[] Covered =
    [
        "POST /api/documents", "GET /api/documents?status&kind", "GET /api/documents/{id}", "PUT /api/documents/{id}/draft", "POST /api/documents/{id}/commit", "POST /api/documents/{id}/dismiss", "DELETE /api/documents/{id}",
        "GET /api/payslips?year", "POST /api/payslips", "PUT /api/payslips/{id}", "DELETE /api/payslips/{id}", "GET /api/payslips/{id}/change",
        "GET /api/contracts", "POST /api/contracts", "PUT /api/contracts/{id}", "DELETE /api/contracts/{id}",
    ];

    [Fact]
    public void Every_door_is_covered() => Assert.Equal(Covered.Order(), DocumentKit.Doors(app, "/api/documents", "/api/payslips", "/api/contracts"));

    [Fact]
    public async Task Ben_gets_nothing_of_Anna_and_changes_nothing_of_hers()
    {
        var (anna, ben) = (await app.PersonAsync("Anna"), await app.PersonAsync("Ben"));
        var file = await DocumentKit.FileAsync(app, anna.Id);
        var waiting = await DocumentKit.ReviewableAsync(app, anna, DocumentKit.SlipDraft("2026-05-31"));
        var pending = (await anna.OkAsync("POST", "/api/documents", new { fileId = file, kind = "payslip" }));
        _ = pending;
        var committed = await DocumentKit.ReviewableAsync(app, anna, DocumentKit.SlipDraft("2026-04-30"));
        var slip = (await anna.OkAsync("POST", $"/api/documents/{committed}/commit", new { replace = false })).GetGuid();
        var before2 = (await anna.OkAsync("POST", "/api/payslips", new { period = "2026-03-01", gross = 4000m, net = 2600m, payout = 2600m })).GetGuid();
        var state = (await anna.OkAsync("POST", "/api/contracts", new { validFrom = "2025-01-01", kind = "contract", grossMonthly = 5000m, employer = "Beispiel GmbH" })).GetGuid();
        var before = await SnapshotAsync(anna.Id);

        // reading: nothing of hers
        Assert.Equal(0, (await ben.OkAsync("GET", "/api/documents")).GetArrayLength());
        Assert.Equal(0, (await ben.OkAsync("GET", "/api/documents?status=needs_review&kind=payslip")).GetArrayLength());
        Assert.Equal(0, (await ben.OkAsync("GET", "/api/payslips?year=2026")).GetArrayLength());
        var contracts = await ben.OkAsync("GET", "/api/contracts");
        Assert.Equal(0, contracts.GetProperty("states").GetArrayLength());
        Assert.Equal(0, contracts.GetProperty("events").GetArrayLength());
        Assert.Equal(0, contracts.GetProperty("hints").GetArrayLength());
        foreach (var url in new[] { $"/api/documents/{waiting}", $"/api/payslips/{slip}/change", $"/api/payslips/{before2}/change" })
            Assert.Equal(HttpStatusCode.NotFound, (await ben.FailAsync("GET", url)).Status);

        // making a document of her file: not found, and nothing is made for him
        Assert.Equal(HttpStatusCode.NotFound, (await ben.FailAsync("POST", "/api/documents", new { fileId = file, kind = "payslip" })).Status);
        Assert.Equal(0, int.Parse((await app.Kit.ScalarTextAsync("select count(*) from documents where user_id = $1", ben.Id))!));

        // writing on her ids: not found, her rows stay
        var slipBody = new { period = "2026-02-01", gross = 1m, net = 1m, payout = 1m };
        var stateBody = new { validFrom = "2030-01-01", kind = "contract", grossMonthly = 1m };
        Assert.Equal(HttpStatusCode.NotFound, (await ben.FailAsync("PUT", $"/api/documents/{waiting}/draft", new { payslip = new { gross = 1m } })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await ben.FailAsync("POST", $"/api/documents/{waiting}/commit", new { replace = true })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await ben.FailAsync("POST", $"/api/documents/{waiting}/dismiss")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await ben.FailAsync("DELETE", $"/api/documents/{waiting}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await ben.FailAsync("PUT", $"/api/payslips/{slip}", slipBody)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await ben.FailAsync("DELETE", $"/api/payslips/{slip}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await ben.FailAsync("PUT", $"/api/contracts/{state}", stateBody)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await ben.FailAsync("DELETE", $"/api/contracts/{state}")).Status);

        // what he writes himself is his: the same month as hers is no conflict for him, and the rows are his
        var bens = (await ben.OkAsync("POST", "/api/payslips", new { period = "2026-04-15", gross = 1000m, net = 700m, payout = 700m })).GetGuid();
        Assert.Equal(ben.Id.ToString(), await app.Kit.ScalarTextAsync("select user_id from payslips where id = $1", bens));
        Assert.Equal(1, (await ben.OkAsync("GET", "/api/payslips?year=2026")).GetArrayLength());
        Assert.Equal(1, (await anna.OkAsync("GET", "/api/payslips?year=2026")).EnumerateArray().Count(p => p.GetProperty("period").GetString() == "2026-04-01"));

        Assert.Equal(before, await SnapshotAsync(anna.Id));
    }

    /// <summary>Everything stored for a person, as one text: what must not change by what somebody else does.</summary>
    private async Task<string> SnapshotAsync(Guid person) => string.Join("|",
        await app.Kit.ScalarTextAsync("select coalesce(jsonb_agg(d order by id), '[]') from documents d where user_id = $1", person),
        await app.Kit.ScalarTextAsync("select coalesce(jsonb_agg(p order by id), '[]') from payslips p where user_id = $1", person),
        await app.Kit.ScalarTextAsync("select coalesce(jsonb_agg(c order by id), '[]') from contract_states c where user_id = $1", person),
        await app.Kit.ScalarTextAsync("select coalesce(jsonb_agg(f order by id), '[]') from files f where user_id = $1", person),
        await app.Kit.ScalarTextAsync("select count(*) from app_audit where user_id = $1", person));
}
