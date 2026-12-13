using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Base.Web.Files;
using Gehalt.Documents;
using Gehalt.Engine;
using Microsoft.Extensions.DependencyInjection;

namespace Gehalt.Tests;

/// <summary>The document, payslip and contract services through their JSON doors: the duplicate and type refusals, the commit, the payslip month rule, the observer path, the month figures and the audit rows.</summary>
public class DocumentServiceTests(SalaryApp app) : IClassFixture<SalaryApp>
{
    private async Task<int> CountAsync(string sql, params object[] args) => int.Parse((await app.Kit.ScalarTextAsync(sql, args))!);

    private Task<int> AuditCountAsync(Guid person) => CountAsync("select count(*) from app_audit where user_id = $1", person);

    private Task<string?> LastActionAsync(Guid person) => app.Kit.ScalarTextAsync("select action from app_audit where user_id = $1 order by at desc, id desc limit 1", person);

    [Fact]
    public async Task The_same_content_is_refused_with_the_first_document_and_a_type_that_is_not_read_is_refused()
    {
        var p = await app.PersonAsync("Duplicate");
        var sha = new byte[32];
        sha[0] = 9;
        var first = await DocumentKit.FileAsync(app, p.Id, sha: sha);
        var second = await DocumentKit.FileAsync(app, p.Id, sha: sha);
        var id = (await p.OkAsync("POST", "/api/documents", new { fileId = first, kind = "payslip" })).GetGuid();

        var (status, code, fields) = await p.FailAsync("POST", "/api/documents", new { fileId = second, kind = "payslip" });
        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("document.duplicate", code);
        Assert.Equal(id.ToString(), fields.GetProperty("existing").GetString());
        Assert.Equal(1, await CountAsync("select count(*) from documents where user_id = $1", p.Id));

        var text = await DocumentKit.FileAsync(app, p.Id, "text/plain");
        var refused = await p.FailAsync("POST", "/api/documents", new { fileId = text, kind = "payslip" });
        Assert.Equal((HttpStatusCode.BadRequest, "document.type"), (refused.Status, refused.Code));
        Assert.Equal("invalid", (await p.FailAsync("POST", "/api/documents", new { fileId = await DocumentKit.FileAsync(app, p.Id), kind = "pension_statement" })).Code);
        foreach (var media in new[] { "image/jpeg", "image/png", "image/webp" })
            await p.OkAsync("POST", "/api/documents", new { fileId = await DocumentKit.FileAsync(app, p.Id, media), kind = "contract" });
    }

    [Fact]
    public async Task A_reviewed_document_commits_into_one_payslip_and_cannot_be_committed_twice()
    {
        var p = await app.PersonAsync("Commit");
        var doc = await DocumentKit.ReviewableAsync(app, p, DocumentKit.SlipDraft("2026-08-31"));
        var before = await AuditCountAsync(p.Id);

        var slip = (await p.OkAsync("POST", $"/api/documents/{doc}/commit", new { replace = false })).GetGuid();
        Assert.Equal(1, await CountAsync("select count(*) from payslips where user_id = $1", p.Id));
        var rows = (await p.OkAsync("GET", "/api/payslips?year=2026")).EnumerateArray().ToList();
        var row = Assert.Single(rows);
        Assert.Equal(slip, row.GetProperty("id").GetGuid());
        Assert.Equal("2026-08-01", row.GetProperty("period").GetString());       // the month, as the first day
        Assert.Equal(5000m, row.GetProperty("gross").GetDecimal());
        Assert.Equal(3112.34m, row.GetProperty("net").GetDecimal());
        Assert.Equal(735.10m, row.GetProperty("wageTax").GetDecimal());
        Assert.Equal(doc, row.GetProperty("documentId").GetGuid());
        Assert.Equal("committed", (await p.OkAsync("GET", $"/api/documents/{doc}")).GetProperty("row").GetProperty("status").GetString());
        Assert.Equal(before + 2, await AuditCountAsync(p.Id));        // payslip.added and document.committed

        Assert.Equal((HttpStatusCode.Conflict, "document.not_reviewable"), ((await p.FailAsync("POST", $"/api/documents/{doc}/commit", new { replace = true })) is var f ? (f.Status, f.Code) : default));
        Assert.Equal(1, await CountAsync("select count(*) from payslips where user_id = $1", p.Id));

        // a draft without a gross is refused with the field, and nothing is written
        var empty = await DocumentKit.ReviewableAsync(app, p, new DocumentDraft(DocumentKind.Payslip, Payslip: new PayslipDraft(new DateOnly(2026, 9, 1), null, 100m)));
        var bad = await p.FailAsync("POST", $"/api/documents/{empty}/commit", new { replace = false });
        Assert.Equal((HttpStatusCode.BadRequest, "invalid"), (bad.Status, bad.Code));
        Assert.True(bad.Fields.TryGetProperty("gross", out _));
        Assert.Equal("needs_review", await app.Kit.ScalarTextAsync("select status from documents where id = $1", empty));
    }

    [Fact]
    public async Task A_month_has_one_payslip_a_second_asks_and_replace_updates_in_place()
    {
        var p = await app.PersonAsync("Month");
        var first = (await p.OkAsync("POST", "/api/payslips", new { period = "2026-08-03", gross = 5000m, net = 3000m, payout = 3000m })).GetGuid();

        var (status, code, fields) = await p.FailAsync("POST", "/api/payslips", new { period = "2026-08-20", gross = 5100m, net = 3100m, payout = 3100m });
        Assert.Equal((HttpStatusCode.Conflict, "payslip.exists"), (status, code));
        Assert.Equal(first.ToString(), fields.GetProperty("existing").GetString());
        Assert.Equal(1, await CountAsync("select count(*) from payslips where user_id = $1", p.Id));
        Assert.Equal(5000m, decimal.Parse((await app.Kit.ScalarTextAsync("select gross from payslips where id = $1", first))!, System.Globalization.CultureInfo.InvariantCulture));

        var replaced = (await p.OkAsync("POST", "/api/payslips", new { period = "2026-08-20", gross = 5100m, net = 3100m, payout = 3100m, replace = true })).GetGuid();
        Assert.Equal(first, replaced);
        Assert.Equal(1, await CountAsync("select count(*) from payslips where user_id = $1", p.Id));
        var row = (await p.OkAsync("GET", "/api/payslips?year=2026"))[0];
        Assert.Equal(5100m, row.GetProperty("gross").GetDecimal());
        Assert.Equal(3100m, row.GetProperty("net").GetDecimal());

        // the same from a committed document: without replace it asks and nothing changes, with replace the one row gets the document
        var doc = await DocumentKit.ReviewableAsync(app, p, DocumentKit.SlipDraft("2026-08-31", 6000m, 3500m));
        Assert.Equal((HttpStatusCode.Conflict, "payslip.exists"), ((await p.FailAsync("POST", $"/api/documents/{doc}/commit", new { replace = false })) is var c ? (c.Status, c.Code) : default));
        Assert.Equal("needs_review", await app.Kit.ScalarTextAsync("select status from documents where id = $1", doc));
        Assert.Equal(5100m, decimal.Parse((await app.Kit.ScalarTextAsync("select gross from payslips where id = $1", first))!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(first, (await p.OkAsync("POST", $"/api/documents/{doc}/commit", new { replace = true })).GetGuid());
        Assert.Equal(1, await CountAsync("select count(*) from payslips where user_id = $1", p.Id));
        Assert.Equal(doc.ToString(), await app.Kit.ScalarTextAsync("select document_id from payslips where id = $1", first));
        Assert.Equal(6000m, decimal.Parse((await app.Kit.ScalarTextAsync("select gross from payslips where id = $1", first))!, System.Globalization.CultureInfo.InvariantCulture));

        // a change cannot move a payslip onto the month of another one
        var other = (await p.OkAsync("POST", "/api/payslips", new { period = "2026-09-01", gross = 1m, net = 1m, payout = 1m })).GetGuid();
        Assert.Equal("payslip.exists", (await p.FailAsync("PUT", $"/api/payslips/{other}", new { period = "2026-08-10", gross = 1m, net = 1m, payout = 1m })).Code);
        // the database refuses a second one too, whatever a service does
        await Assert.ThrowsAnyAsync<Exception>(() => app.Kit.ScalarTextAsync("insert into payslips (id, user_id, period, gross, net, payout) values ($1, $2, '2026-08-01', 1, 1, 1) returning 1", Guid.NewGuid(), p.Id));
        await Assert.ThrowsAnyAsync<Exception>(() => app.Kit.ScalarTextAsync("insert into payslips (id, user_id, period, gross, net, payout) values ($1, $2, '2026-10-15', 1, 1, 1) returning 1", Guid.NewGuid(), p.Id));
    }

    [Fact]
    public async Task A_contract_document_commits_into_a_state_and_the_change_log_and_hints_are_computed()
    {
        var p = await app.PersonAsync("Contract");
        await p.OkAsync("POST", "/api/contracts", new { validFrom = "2025-01-01", kind = "contract", grossMonthly = 5000m, employer = "Beispiel GmbH", weeklyHours = 40m });
        var doc = await DocumentKit.ReviewableAsync(app, p, DocumentKit.ContractDraft("2026-07-01", 5400m));
        var state = (await p.OkAsync("POST", $"/api/documents/{doc}/commit", new { replace = false })).GetGuid();
        Assert.Equal(doc.ToString(), await app.Kit.ScalarTextAsync("select document_id from contract_states where id = $1", state));
        Assert.Equal("committed", await app.Kit.ScalarTextAsync("select status from documents where id = $1", doc));

        // payslips that keep the old gross after the addendum: a hint, not text
        foreach (var month in new[] { "2026-07-01", "2026-08-01" })
            await p.OkAsync("POST", "/api/payslips", new { period = month, gross = 5000m, net = 3000m, payout = 3000m });
        var view = await p.OkAsync("GET", "/api/contracts");
        Assert.Equal(2, view.GetProperty("states").GetArrayLength());
        var events = view.GetProperty("events").EnumerateArray().ToList();
        Assert.Equal(["raise", "start"], events.Select(e => e.GetProperty("badge").GetString()));
        Assert.Equal("addendum", events[0].GetProperty("title").GetProperty("kind").GetString());
        var hint = Assert.Single(view.GetProperty("hints").EnumerateArray());
        Assert.Equal("change_detected", hint.GetProperty("kind").GetString());
        Assert.Equal("2026-07-01", hint.GetProperty("month").GetString());
        Assert.Equal(5400m, hint.GetProperty("contract").GetDecimal());

        // the same kind from the same day: asks (a contract state of the day exists)
        var again = await DocumentKit.ReviewableAsync(app, p, DocumentKit.ContractDraft("2026-07-01", 5500m));
        Assert.Equal("contract_state.exists", (await p.FailAsync("POST", $"/api/documents/{again}/commit", new { replace = false })).Code);
        Assert.Equal(state, (await p.OkAsync("POST", $"/api/documents/{again}/commit", new { replace = true })).GetGuid());
        Assert.Equal(2, await CountAsync("select count(*) from contract_states where user_id = $1", p.Id));
    }

    [Fact]
    public async Task A_review_marks_the_corrected_fields_manual_and_works_only_while_it_waits_for_one()
    {
        var p = await app.PersonAsync("Review");
        var doc = await DocumentKit.ReviewableAsync(app, p, DocumentKit.SlipDraft("2026-08-31", 5000m, 3112.34m));
        await p.OkAsync("PUT", $"/api/documents/{doc}/draft", new { payslip = new { period = "2026-08-31", gross = 5000m, net = 3200m, payout = 3100.34m, wageTax = 735.10m, bonus = 500m, note = "checked" } });

        var fields = (await p.OkAsync("GET", $"/api/documents/{doc}")).GetProperty("draft").GetProperty("fields");
        Assert.Equal("manual", fields.GetProperty("net").GetProperty("source").GetString());
        Assert.Equal(1m, fields.GetProperty("net").GetProperty("confidence").GetDecimal());
        Assert.Equal("manual", fields.GetProperty("note").GetProperty("source").GetString());
        Assert.Equal("parser", fields.GetProperty("gross").GetProperty("source").GetString());       // not corrected: its provenance stays
        Assert.False(fields.TryGetProperty("wageTax", out _));

        Assert.Equal("invalid", (await p.FailAsync("PUT", $"/api/documents/{doc}/draft", new { payslip = new { gross = 2000000m } })).Code);
        Assert.Equal("invalid", (await p.FailAsync("PUT", $"/api/documents/{doc}/draft", new { })).Code);
        var pending = (await p.OkAsync("POST", "/api/documents", new { fileId = await DocumentKit.FileAsync(app, p.Id), kind = "payslip" })).GetGuid();
        Assert.Equal((HttpStatusCode.Conflict, "document.not_reviewable"), ((await p.FailAsync("PUT", $"/api/documents/{pending}/draft", new { payslip = new { gross = 1m } })) is var f ? (f.Status, f.Code) : default));
    }

    [Fact]
    public async Task A_dismissed_document_stays_and_is_not_found_again_and_a_deleted_one_takes_its_file_with_it()
    {
        var p = await app.PersonAsync("Dismiss");
        var file = await DocumentKit.FileAsync(app, p.Id);
        var doc = (await p.OkAsync("POST", "/api/documents", new { fileId = file, kind = "payslip" })).GetGuid();
        await p.OkAsync("POST", $"/api/documents/{doc}/dismiss");
        Assert.Equal("dismissed", await app.Kit.ScalarTextAsync("select status from documents where id = $1", doc));
        Assert.Equal("document.duplicate", (await p.FailAsync("POST", "/api/documents", new { fileId = file, kind = "payslip" })).Code);        // the row stays
        Assert.Equal("document.not_dismissable", (await p.FailAsync("POST", $"/api/documents/{doc}/dismiss")).Code);
        Assert.Single((await p.OkAsync("GET", "/api/documents?status=dismissed")).EnumerateArray());

        var made = await DocumentKit.ReviewableAsync(app, p, DocumentKit.SlipDraft("2026-03-31"));
        var slip = (await p.OkAsync("POST", $"/api/documents/{made}/commit", new { replace = false })).GetGuid();
        var madeFile = await app.Kit.ScalarTextAsync("select file_id from documents where id = $1", made);
        await p.OkAsync("DELETE", $"/api/documents/{made}");
        Assert.Equal(0, await CountAsync("select count(*) from documents where id = $1", made));
        Assert.NotNull(await app.Kit.ScalarTextAsync("select deleted_at from files where id = $1", Guid.Parse(madeFile!)));
        Assert.Null(await app.Kit.ScalarTextAsync("select document_id from payslips where id = $1", slip));        // the payslip stays, without the link
        Assert.Equal("not_found", (await p.FailAsync("GET", $"/api/documents/{made}")).Code);
    }

    // Review finding 3: with both parts sent only the payslip part was checked. Without the fix this PUT is accepted.
    [Fact]
    public async Task A_review_checks_every_part_that_is_sent()
    {
        var p = await app.PersonAsync("BothParts");
        var doc = await DocumentKit.ReviewableAsync(app, p, DocumentKit.ContractDraft("2026-07-01", 5400m));

        var bad = await p.FailAsync("PUT", $"/api/documents/{doc}/draft", new { payslip = new { }, contract = new { grossMonthly = 2000000m } });

        Assert.Equal("invalid", bad.Code);
        Assert.True(bad.Fields.TryGetProperty("grossMonthly", out _));
    }

    // Review finding 8: the observer runs with the request's token after the file is stored; a cancelled request must not
    // leave a file without its document. Without the fix a cancelled token throws before the document is made.
    [Fact]
    public async Task A_cancelled_upload_request_still_makes_the_document()
    {
        var member = await app.PersonAsync("Cancelled");
        var observer = app.Kit.App.Services.GetServices<IFileObserver>().OfType<UploadObserver>().Single();
        var file = await DocumentKit.FileAsync(app, member.Id, ownerKey: UploadObserver.PayslipKey);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await observer.SavedAsync(DocumentKit.Stored(file, member.Id, UploadObserver.PayslipKey), "", cancelled.Token);

        Assert.Equal(1, await CountAsync("select count(*) from documents where user_id = $1", member.Id));
        Assert.Null(await app.Kit.ScalarTextAsync("select deleted_at from files where id = $1", file));
    }

    [Fact]
    public async Task A_saved_file_with_the_key_of_a_document_becomes_one_and_a_refused_file_is_deleted_again()
    {
        var member = await app.PersonAsync("Observer");
        var viewer = await app.PersonAsync("Viewer", "viewer");
        var observer = app.Kit.App.Services.GetServices<IFileObserver>().OfType<UploadObserver>().Single();

        var good = await DocumentKit.FileAsync(app, member.Id, ownerKey: UploadObserver.PayslipKey);
        await observer.SavedAsync(DocumentKit.Stored(good, member.Id, UploadObserver.PayslipKey), "", CancellationToken.None);
        var doc = Assert.Single((await member.OkAsync("GET", "/api/documents?status=pending&kind=payslip")).EnumerateArray());
        Assert.Equal(good, doc.GetProperty("fileId").GetGuid());
        Assert.Equal("upload", doc.GetProperty("source").GetString());
        Assert.Null(await app.Kit.ScalarTextAsync("select deleted_at from files where id = $1", good));

        var contract = await DocumentKit.FileAsync(app, member.Id, "image/png", UploadObserver.ContractKey);
        await observer.SavedAsync(DocumentKit.Stored(contract, member.Id, UploadObserver.ContractKey, "image/png"), "", CancellationToken.None);
        Assert.Single((await member.OkAsync("GET", "/api/documents?kind=contract")).EnumerateArray());

        // a type that is not read, the same content again, and a person who may not write documents: no document, the new file is deleted
        var text = await DocumentKit.FileAsync(app, member.Id, "text/plain", UploadObserver.PayslipKey);
        await observer.SavedAsync(DocumentKit.Stored(text, member.Id, UploadObserver.PayslipKey, "text/plain"), "", CancellationToken.None);
        Assert.NotNull(await app.Kit.ScalarTextAsync("select deleted_at from files where id = $1", text));
        var same = DocumentKit.Stored(Guid.NewGuid(), member.Id, UploadObserver.PayslipKey) with { Sha256 = DocumentKit.Stored(good, member.Id, "").Sha256 };
        await app.Kit.ScalarTextAsync("insert into files (id, user_id, owner_key, name, media_type, declared_type, size, sha256, created_at) values ($1, $2, $3, 'a', 'application/pdf', '', 1, $4, now()) returning 1", same.Id, member.Id, same.OwnerKey, same.Sha256);
        await observer.SavedAsync(same, "", CancellationToken.None);
        Assert.NotNull(await app.Kit.ScalarTextAsync("select deleted_at from files where id = $1", same.Id));
        var denied = await DocumentKit.FileAsync(app, viewer.Id, ownerKey: UploadObserver.PayslipKey);
        await observer.SavedAsync(DocumentKit.Stored(denied, viewer.Id, UploadObserver.PayslipKey), "", CancellationToken.None);
        Assert.NotNull(await app.Kit.ScalarTextAsync("select deleted_at from files where id = $1", denied));
        Assert.Equal(0, await CountAsync("select count(*) from documents where user_id = $1", viewer.Id));
        Assert.Equal(2, await CountAsync("select count(*) from documents where user_id = $1", member.Id));

        // another key is no business of this observer
        var other = await DocumentKit.FileAsync(app, member.Id, ownerKey: "item:1");
        await observer.SavedAsync(DocumentKit.Stored(other, member.Id, "item:1"), "", CancellationToken.None);
        Assert.Null(await app.Kit.ScalarTextAsync("select deleted_at from files where id = $1", other));
        Assert.Equal(2, await CountAsync("select count(*) from documents where user_id = $1", member.Id));
    }

    [Fact]
    public async Task A_viewer_reads_documents_and_payslips_but_writes_nothing()
    {
        var viewer = await app.PersonAsync("ViewerOnly", "viewer");
        Assert.Equal(0, (await viewer.OkAsync("GET", "/api/documents")).GetArrayLength());
        Assert.Equal(0, (await viewer.OkAsync("GET", "/api/payslips?year=2026")).GetArrayLength());
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.FailAsync("POST", "/api/documents", new { fileId = Guid.NewGuid(), kind = "payslip" })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.FailAsync("POST", "/api/payslips", new { period = "2026-01-01", gross = 1m, net = 1m, payout = 1m })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.FailAsync("POST", $"/api/documents/{Guid.NewGuid()}/commit", new { replace = false })).Status);
    }

    [Fact]
    public async Task The_months_of_a_year_take_gross_and_net_from_a_payslip_and_say_so()
    {
        var p = await app.PersonAsync("Figures");
        await p.AddEventAsync("2026-01-01", new CompensationProfileInput("Test", 71234m));
        var computed = (await p.OkAsync("GET", "/api/salary/months?year=2026")).EnumerateArray().ToList();
        await p.OkAsync("POST", "/api/payslips", new { period = "2026-03-01", gross = 4321.5m, net = 2800.25m, payout = 2800.25m });
        var months = (await p.OkAsync("GET", "/api/salary/months?year=2026")).EnumerateArray().ToList();

        Assert.Equal(12, months.Count);
        var march = months.Single(m => m.GetProperty("month").GetInt32() == 3);
        Assert.Equal("payslip", march.GetProperty("source").GetString());
        Assert.Equal(4321.5m, march.GetProperty("gross").GetDecimal());
        Assert.Equal(2800.25m, march.GetProperty("net").GetDecimal());
        Assert.All(months.Where(m => m.GetProperty("month").GetInt32() != 3), m => Assert.Equal("computed", m.GetProperty("source").GetString()));
        Assert.Equal(computed[0].GetProperty("net").GetDecimal(), months[0].GetProperty("net").GetDecimal());        // the others are the engine's

        // a person with payslips and no profile still sees the months of the payslips
        var q = await app.PersonAsync("FiguresNoProfile");
        await q.OkAsync("POST", "/api/payslips", new { period = "2026-05-01", gross = 10m, net = 7m, payout = 7m });
        var only = Assert.Single((await q.OkAsync("GET", "/api/salary/months?year=2026")).EnumerateArray());
        Assert.Equal((5, "payslip"), (only.GetProperty("month").GetInt32(), only.GetProperty("source").GetString()));
        Assert.Equal(0, (await q.OkAsync("GET", "/api/salary/months?year=2025")).GetArrayLength());
    }

    [Fact]
    public async Task The_net_change_explains_the_payout_against_the_month_before_to_the_cent()
    {
        var p = await app.PersonAsync("Explain");
        var may = (await p.OkAsync("POST", "/api/payslips", new { period = "2026-05-01", gross = 5000m, net = 3248m, payout = 3248m, wageTax = 700m, pensionIns = 465m, unemploymentIns = 65m, healthIns = 420m, careIns = 102m })).GetGuid();
        var june = (await p.OkAsync("POST", "/api/payslips", new { period = "2026-06-01", gross = 5400m, net = 3475m, payout = 3470m, wageTax = 790m, pensionIns = 502m, unemploymentIns = 70m, healthIns = 453m, careIns = 110m })).GetGuid();

        var none = await p.OkAsync("GET", $"/api/payslips/{may}/change");
        Assert.Equal(0, none.GetProperty("rows").GetArrayLength());
        Assert.False(none.TryGetProperty("against", out _));

        var change = await p.OkAsync("GET", $"/api/payslips/{june}/change");
        Assert.Equal("2026-05-01", change.GetProperty("against").GetString());
        var rows = change.GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(222m, change.GetProperty("total").GetDecimal());
        Assert.Equal(222m, rows.Sum(r => r.GetProperty("delta").GetDecimal()));
        Assert.Equal("gross", rows[0].GetProperty("field").GetString());
        Assert.Equal("other", rows[^1].GetProperty("field").GetString());
        Assert.Equal(-5m, rows[^1].GetProperty("delta").GetDecimal());
    }

    [Fact]
    public async Task Each_write_leaves_its_audit_rows_without_an_amount_or_a_name()
    {
        var p = await app.PersonAsync("Audit2");
        var count = await AuditCountAsync(p.Id);
        async Task<T> One<T>(string action, Func<Task<T>> write, int rows = 1)
        {
            var result = await write();
            count += rows;
            Assert.Equal(count, await AuditCountAsync(p.Id));
            Assert.Equal(action, await LastActionAsync(p.Id));
            return result;
        }
        Guid slip = default, state = default;
        slip = await One("payslip.added", async () => (await p.OkAsync("POST", "/api/payslips", new { period = "2026-02-01", gross = 4711.23m, net = 3333.21m, payout = 3333.21m })).GetGuid());
        await One("payslip.updated", async () => await p.OkAsync("PUT", $"/api/payslips/{slip}", new { period = "2026-02-01", gross = 4712.34m, net = 3333.21m, payout = 3333.21m }));
        await One("payslip.replaced", async () => await p.OkAsync("POST", "/api/payslips", new { period = "2026-02-09", gross = 4713.45m, net = 3333.21m, payout = 3333.21m, replace = true }));
        state = await One("contract_state.added", async () => (await p.OkAsync("POST", "/api/contracts", new { validFrom = "2026-01-01", kind = "contract", grossMonthly = 4814.56m, employer = "Muster-Firma" })).GetGuid());
        await One("contract_state.updated", async () => await p.OkAsync("PUT", $"/api/contracts/{state}", new { validFrom = "2026-01-01", kind = "contract", grossMonthly = 4815.67m, employer = "Muster-Firma" }));
        await One("contract_state.deleted", async () => await p.OkAsync("DELETE", $"/api/contracts/{state}"));
        await One("payslip.deleted", async () => await p.OkAsync("DELETE", $"/api/payslips/{slip}"));

        var file = await DocumentKit.FileAsync(app, p.Id);
        var doc = await One("document.uploaded", async () => (await p.OkAsync("POST", "/api/documents", new { fileId = file, kind = "payslip" })).GetGuid());
        await app.Kit.ScalarTextAsync("update documents set status = 'needs_review', draft = $2::jsonb where id = $1 returning 1", doc, DocumentJson.Write(DocumentKit.SlipDraft("2026-04-30", 4916.78m, 3434.32m)));
        await One("document.reviewed", async () => await p.OkAsync("PUT", $"/api/documents/{doc}/draft", new { payslip = new { period = "2026-04-30", gross = 4917.89m, net = 3434.32m, payout = 3434.32m, note = "Muster-Notiz" } }));
        await One("document.committed", async () => await p.OkAsync("POST", $"/api/documents/{doc}/commit", new { replace = false }), rows: 2);
        await One("document.deleted", async () => await p.OkAsync("DELETE", $"/api/documents/{doc}"));
        var other = (await p.OkAsync("POST", "/api/documents", new { fileId = await DocumentKit.FileAsync(app, p.Id), kind = "contract" })).GetGuid();
        count++;
        await One("document.dismissed", async () => await p.OkAsync("POST", $"/api/documents/{other}/dismiss"));

        var details = await app.Kit.ScalarTextAsync("select string_agg(detail::text, ' ') from app_audit where user_id = $1", p.Id);
        Assert.DoesNotMatch(new Regex(@"4711|4712|4713|4814|4815|4916|4917|3333|3434|Muster"), details!);
        // a refused write leaves none
        var failed = await AuditCountAsync(p.Id);
        await p.FailAsync("POST", "/api/payslips", new { period = "2026-02-01", gross = -1m, net = 1m, payout = 1m });
        await p.FailAsync("POST", "/api/documents", new { fileId = Guid.NewGuid(), kind = "payslip" });
        Assert.Equal(failed, await AuditCountAsync(p.Id));
    }
}
