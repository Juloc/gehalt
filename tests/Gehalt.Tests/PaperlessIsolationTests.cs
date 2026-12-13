using System.Net;
using System.Text;
using System.Text.Json;
using Base.Accounts;
using Gehalt.Integrations.Paperless;
using Gehalt.Paperless;

namespace Gehalt.Tests;

/// <summary>
/// DATA-03 for the Paperless part: Ben gets "not connected" for everything of Anna's connection on every door, what he writes touches nothing of hers, and a token he did not give is never used for him. And the token of a test (a made-up word)
/// is in no answer, no log line, no audit row and not in the database in the clear. A new door turns <see cref="Every_door_is_covered"/> red until it is covered here too.
/// </summary>
public class PaperlessIsolationTests(PaperlessApp app) : IClassFixture<PaperlessApp>
{
    private const string AnnasToken = "annas-token-7f3a91c2d4e8b650";
    private const string BensToken = "bens-token-1b5e08a6c9d37f24";
    private const string Address = "https://paperless.example.com/";

    private static readonly string[] Covered =
    [
        "GET /api/paperless", "PUT /api/paperless", "DELETE /api/paperless",
        "POST /api/paperless/test", "GET /api/paperless/preview", "GET /api/paperless/names?kind",
    ];

    private static object Connection(string address, string? token, string payslips = PaperlessPatterns.DefaultPayslipTypes) =>
        new { address, token, query = new { payslipTypes = payslips, contractTypes = PaperlessPatterns.DefaultContractTypes, text = "" } };

    [Fact]
    public void Every_door_is_covered() => Assert.Equal(Covered.Order(), app.Doors("/api/paperless"));

    [Fact]
    public async Task Ben_gets_nothing_of_Annas_connection_and_changes_nothing_of_hers()
    {
        app.Source.Reset();
        var (anna, ben) = (await app.PersonAsync("Anna"), await app.PersonAsync("Ben"));
        await anna.OkAsync("PUT", "/api/paperless", Connection(Address, AnnasToken));
        var before = await SnapshotAsync(anna.Id);
        app.Source.Calls.Clear();

        // reading: nothing of hers
        var shown = await ben.OkAsync("GET", "/api/paperless");
        Assert.False(shown.GetProperty("connected").GetBoolean());
        Assert.False(shown.GetProperty("hasToken").GetBoolean());
        Assert.Equal("", shown.GetProperty("address").GetString());
        foreach (var (method, url) in new[] { ("POST", "/api/paperless/test"), ("GET", "/api/paperless/preview"), ("GET", "/api/paperless/names?kind=tags"), ("DELETE", "/api/paperless") })
        {
            var (status, code, _) = await ben.FailAsync(method, url);
            Assert.Equal((HttpStatusCode.NotFound, "paperless.not_connected"), (status, code));
        }
        Assert.Empty(app.Source.Calls);       // not one call went to a Paperless for him, and none with her token

        // writing with her address and no token: his own token is needed, hers is not used for him
        var (refused, refusedCode, _) = await ben.FailAsync("PUT", "/api/paperless", Connection(Address, null));
        Assert.Equal((HttpStatusCode.BadRequest, "paperless.token_required"), (refused, refusedCode));
        Assert.Empty(app.Source.Calls);

        // what he saves is his
        await ben.OkAsync("PUT", "/api/paperless", Connection("https://other.example.com/", BensToken, payslips: "lohn"));
        Assert.Equal(new[] { BensToken }, app.Source.Calls.Select(c => c.Token).ToArray());
        Assert.Equal(ben.Id.ToString(), await app.Kit.ScalarTextAsync("select user_id from paperless_connections where base_url = 'https://other.example.com/'"));
        Assert.Equal("lohn", (await ben.OkAsync("GET", "/api/paperless")).GetProperty("query").GetProperty("payslipTypes").GetString());
        Assert.Equal(Address, (await anna.OkAsync("GET", "/api/paperless")).GetProperty("address").GetString());

        // deleting is his own row only
        await ben.OkAsync("DELETE", "/api/paperless");
        Assert.Equal("1", await app.Kit.ScalarTextAsync("select count(*) from paperless_connections where user_id = $1", anna.Id));
        Assert.Equal(before, await SnapshotAsync(anna.Id));
    }

    [Fact]
    public void A_sealed_token_copied_into_another_persons_row_does_not_open()
    {
        var box = new SecretBox(Convert.ToBase64String(Enumerable.Repeat((byte)9, 32).ToArray()));
        var (anna, ben) = (Guid.NewGuid(), Guid.NewGuid());
        var sealedValue = PaperlessConnections.Seal(box, anna, AnnasToken);
        var row = new PaperlessConnections.Row(Address, sealedValue, "{}", null, null);

        Assert.Equal(AnnasToken, PaperlessConnections.TargetOf(box, anna, row)?.Token);
        Assert.Null(PaperlessConnections.TargetOf(box, ben, row));
        Assert.True(sealedValue.AsSpan().IndexOf(Encoding.UTF8.GetBytes(AnnasToken)) < 0);       // sealed, not just stored
    }

    [Fact]
    public async Task The_token_is_in_no_answer_no_log_no_audit_row_and_not_in_the_database_in_the_clear()
    {
        var token = "secret-token-5c2e91a07bd4f368";
        app.Source.Reset();
        var anna = await app.PersonAsync("Anna Secret");
        var answers = new List<string>();
        async Task<string> Capture(string method, string url, object? body = null)
        {
            using var response = await anna.SendAsync(method, url, body);
            var text = await response.Content.ReadAsStringAsync() + string.Join(";", response.Headers.Select(h => h.Key + "=" + string.Join(",", h.Value)));
            answers.Add(text);
            return text;
        }
        app.Source.DocumentTypes.Add(new(1, "Lohnabrechnung"));
        app.Source.Documents.Add(new(11, "Lohn 05", new DateOnly(2026, 5, 31), null, 1, null, []));

        await Capture("PUT", "/api/paperless", Connection(Address, token));
        await Capture("GET", "/api/paperless");
        await Capture("POST", "/api/paperless/test");
        await Capture("GET", "/api/paperless/preview");
        await Capture("GET", "/api/paperless/names?kind=document_types");
        // a failure that carries the token in its words would show here too: the reader's failures are codes
        app.Source.Failure = new Base.Core.Error(Base.Core.ErrorKind.BadGateway, PaperlessCodes.Refused, "refused");
        await Capture("POST", "/api/paperless/test");
        await Capture("PUT", "/api/paperless", Connection(Address, token));
        app.Source.Failure = null;
        await Capture("PUT", "/api/paperless", Connection(Address, null));       // the stored token, for the same address
        await Capture("PUT", "/api/paperless", Connection(Address, "bad token with spaces"));
        await Capture("PUT", "/api/paperless", Connection("http://127.0.0.1:8000/", token));
        await Capture("DELETE", "/api/paperless");

        // the reader was given the token every time it was called, from the sealed copy when the person gave none
        Assert.All(app.Source.Calls, c => Assert.Equal(token, c.Token));
        Assert.True(app.Source.Calls.Count >= 6);
        Assert.All(answers, a => Assert.DoesNotContain(token, a));
        Assert.All(app.Log.Lines, l => Assert.DoesNotContain(token, l));
        Assert.All(app.Log.Lines, l => Assert.DoesNotContain("bad token with spaces", l));
        Assert.Equal("0", await app.Kit.ScalarTextAsync("select count(*) from app_audit where detail::text ilike '%' || $1 || '%' or action ilike '%' || $1 || '%'", token));
        Assert.Equal("2", await app.Kit.ScalarTextAsync("select count(*) from app_audit where user_id = $1 and action = 'paperless.connected' and subject = $1", anna.Id));
        Assert.Equal("1", await app.Kit.ScalarTextAsync("select count(*) from app_audit where user_id = $1 and action = 'paperless.removed' and subject = $1", anna.Id));
        Assert.Equal("0", await app.Kit.ScalarTextAsync("select count(*) from app_audit where user_id = $1 and (detail::text ilike '%http%' or detail::text ilike '%example%')", anna.Id));

        // and the sealed value in the table is not the token
        await anna.OkAsync("PUT", "/api/paperless", Connection(Address, token));
        Assert.Equal("0", await app.Kit.ScalarTextAsync("select position(convert_to($1::text, 'UTF8') in token_sealed) from paperless_connections where user_id = $2", token, anna.Id));
    }

    [Fact]
    public async Task A_new_address_needs_a_new_token_and_a_failed_test_stores_nothing()
    {
        app.Source.Reset();
        var anna = await app.PersonAsync("Anna Address");
        await anna.OkAsync("PUT", "/api/paperless", Connection(Address, AnnasToken));
        var before = await SnapshotAsync(anna.Id);

        var (_, code, _) = await anna.FailAsync("PUT", "/api/paperless", Connection("https://moved.example.com/", null));
        Assert.Equal("paperless.token_required", code);

        app.Source.Failure = new Base.Core.Error(Base.Core.ErrorKind.BadGateway, PaperlessCodes.Refused, "refused");
        var (status, refusedCode, _) = await anna.FailAsync("PUT", "/api/paperless", Connection("https://moved.example.com/", BensToken));
        app.Source.Failure = null;
        Assert.Equal((HttpStatusCode.BadGateway, PaperlessCodes.Refused), (status, refusedCode));

        Assert.Equal(before, await SnapshotAsync(anna.Id));
    }

    [Fact]
    public async Task A_viewer_reads_but_cannot_connect_or_remove()
    {
        var viewer = await app.PersonAsync("Vera", "viewer");

        Assert.False((await viewer.OkAsync("GET", "/api/paperless")).GetProperty("connected").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.FailAsync("PUT", "/api/paperless", Connection(Address, AnnasToken))).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.FailAsync("DELETE", "/api/paperless")).Status);
    }

    [Fact]
    public async Task The_preview_shows_only_finds_of_a_type_the_patterns_match_and_nothing_when_none_matches()
    {
        app.Source.Reset();
        var anna = await app.PersonAsync("Anna Preview");
        app.Source.DocumentTypes.AddRange([new(1, "Lohnabrechnung"), new(2, "Rechnung"), new(3, "Arbeitsvertrag")]);
        app.Source.Documents.AddRange([new(10, "Mai", new DateOnly(2026, 5, 31), null, 1, null, []), new(11, "Strom", null, null, 2, null, []), new(12, "Vertrag", null, null, 3, null, [])]);
        await anna.OkAsync("PUT", "/api/paperless", Connection(Address, AnnasToken));

        var preview = await anna.OkAsync("GET", "/api/paperless/preview");

        Assert.Equal(new[] { (10L, "payslip"), (12L, "contract") }, preview.GetProperty("finds").EnumerateArray().Select(f => (f.GetProperty("id").GetInt64(), f.GetProperty("kind").GetString()!)).ToArray());
        Assert.Equal(new long[] { 1, 3 }, app.Source.LastQuery!.DocumentTypeIds!.Order().ToArray());

        await anna.OkAsync("PUT", "/api/paperless", Connection(Address, null, payslips: "gibtesnicht"));
        app.Source.Reset();
        app.Source.DocumentTypes.AddRange([new(1, "Lohnabrechnung"), new(3, "Arbeitsvertrag")]);
        var none = await anna.OkAsync("GET", "/api/paperless/preview");
        // the contract pattern still matches one type, so there is something to look for; with both patterns off nothing is asked for at all
        Assert.Equal(1, none.GetProperty("matchedTypes").GetInt32());
    }

    [Fact]
    public async Task Wrong_input_names_every_wrong_field_and_stores_nothing()
    {
        var anna = await app.PersonAsync("Anna Fields");

        var (status, code, fields) = await anna.FailAsync("PUT", "/api/paperless", new { address = "ftp://x", token = "a b", query = new { payslipTypes = "(", contractTypes = "", text = "" } });

        Assert.Equal((HttpStatusCode.BadRequest, "invalid"), (status, code));
        Assert.Equal(new[] { "address", "query.contractTypes", "query.payslipTypes", "token" }, fields.EnumerateObject().Select(p => p.Name).Order().ToArray());
        Assert.Equal("0", await app.Kit.ScalarTextAsync("select count(*) from paperless_connections where user_id = $1", anna.Id));
        Assert.Equal(HttpStatusCode.BadRequest, (await anna.FailAsync("GET", "/api/paperless/names?kind=nonsense")).Status);
    }

    /// <summary>Everything stored for a person around the connection, as one text: what must not change by what somebody else does.</summary>
    private async Task<string> SnapshotAsync(Guid person) => string.Join("|",
        await app.Kit.ScalarTextAsync("select coalesce(jsonb_agg(c order by user_id), '[]') from paperless_connections c where user_id = $1", person),
        await app.Kit.ScalarTextAsync("select count(*) from app_audit where user_id = $1", person));
}
