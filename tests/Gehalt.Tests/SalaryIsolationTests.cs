using System.Net;
using System.Text.Json;
using Gehalt.Engine;

namespace Gehalt.Tests;

/// <summary>
/// DATA-03: Ben gets "not found" (or an empty answer for a list) for everything of Anna, on every door of the salary part, and what he writes on her ids changes nothing of hers.
/// Afterwards Anna's rows are read from the database again and are the same. A new door turns <see cref="Every_door_is_covered"/> red until it is covered here too.
/// </summary>
public class SalaryIsolationTests(SalaryApp app) : IClassFixture<SalaryApp>
{
    private static readonly string[] Covered =
    [
        "GET /api/salary/profile", "PUT /api/salary/profile",
        "GET /api/salary/history", "POST /api/salary/history", "PUT /api/salary/history/{id}", "DELETE /api/salary/history/{id}",
        "GET /api/salary/timeline?from&to", "GET /api/salary/months?year", "GET /api/salary/next",
        "GET /api/salary/other-income/types", "GET /api/salary/other-income", "POST /api/salary/other-income", "PUT /api/salary/other-income/{id}", "DELETE /api/salary/other-income/{id}",
    ];

    private static readonly CompensationProfileInput Annas = new("Anna", 71234m, AnnualBonus: 1000m);
    private static readonly CompensationProfileInput Bens = new("Ben", 40000m);

    [Fact]
    public void Every_door_is_covered() => Assert.Equal(Covered.Order(), app.Doors());

    [Fact]
    public async Task Ben_gets_nothing_of_Anna_and_changes_nothing_of_hers()
    {
        var (anna, ben) = (await app.PersonAsync("Anna"), await app.PersonAsync("Ben"));
        await anna.OkAsync("PUT", "/api/salary/profile", new { profile = SalaryApp.Json(Annas), payDay = 15 });
        var first = await anna.AddEventAsync("2025-01-01", Annas);
        var second = await anna.AddEventAsync("2026-01-01", Annas with { AnnualGross = 80000m });
        var income = (await anna.AddOtherAsync("kindergeld", 250m)).GetGuid();
        var before = await SnapshotAsync(anna.Id);

        // reading: nothing of hers
        Assert.False((await ben.OkAsync("GET", "/api/salary/profile")).TryGetProperty("profile", out _));        // the door writes no null
        Assert.Equal(0, (await ben.OkAsync("GET", "/api/salary/history")).GetArrayLength());
        Assert.Equal(0, (await ben.OkAsync("GET", "/api/salary/timeline?from=2020-01-01&to=2026-06-01")).GetProperty("points").GetArrayLength());
        Assert.Equal(0, (await ben.OkAsync("GET", "/api/salary/months?year=2026")).GetArrayLength());
        Assert.Equal(JsonValueKind.Undefined, (await ben.OkAsync("GET", "/api/salary/next")).TryGetProperty("date", out var date) ? date.ValueKind : JsonValueKind.Undefined);
        Assert.Equal(0, (await ben.OkAsync("GET", "/api/salary/other-income")).GetArrayLength());
        Assert.True((await ben.OkAsync("GET", "/api/salary/other-income/types")).GetArrayLength() > 0);       // the suggestions are nobody's data

        // writing on her ids: not found, her rows stay
        foreach (var id in new[] { first, second })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await ben.FailAsync("PUT", $"/api/salary/history/{id}", new { effectiveDate = "2026-02-01", eventType = "job", title = "Takeover", profile = SalaryApp.Json(Bens) })).Status);
            Assert.Equal(HttpStatusCode.NotFound, (await ben.FailAsync("DELETE", $"/api/salary/history/{id}")).Status);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await ben.FailAsync("PUT", $"/api/salary/other-income/{income}", new { incomeType = "x", monthlyAmount = 1m, validFrom = "2026-01-01" })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await ben.FailAsync("DELETE", $"/api/salary/other-income/{income}")).Status);

        // what he writes himself is his: his profile and his event are not hers
        await ben.OkAsync("PUT", "/api/salary/profile", new { profile = SalaryApp.Json(Bens) });
        var bens = await ben.AddEventAsync("2026-01-01", Bens);
        Assert.Equal(ben.Id.ToString(), await app.Kit.ScalarTextAsync("select user_id from history_events where id = $1", bens));
        Assert.Equal("Anna", (await anna.OkAsync("GET", "/api/salary/profile")).GetProperty("profile").GetProperty("name").GetString());
        Assert.Equal(2, (await anna.OkAsync("GET", "/api/salary/history")).GetArrayLength());

        // the pages: her events are not found for him, in the form, in the question and in a post to either
        foreach (var url in new[] { $"/history/{first}", $"/history/{first}/delete" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await ben.SendAsync("GET", url)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await ben.PostFormAsync(url, new Dictionary<string, string> { ["effectiveDate"] = "2026-02-01", ["annualGross"] = "1" })).StatusCode);
        }
        foreach (var url in new[] { "/", "/history" })
            Assert.DoesNotMatch(@"71\.234|80\.000", await (await ben.SendAsync("GET", url)).Content.ReadAsStringAsync());

        Assert.Equal(before, await SnapshotAsync(anna.Id));
    }

    /// <summary>Everything stored for a person, as one text: what must not change by what somebody else does.</summary>
    private async Task<string> SnapshotAsync(Guid person) => string.Join("|",
        await app.Kit.ScalarTextAsync("select coalesce(jsonb_agg(p order by user_id), '[]') from profiles p where user_id = $1", person),
        await app.Kit.ScalarTextAsync("select coalesce(jsonb_agg(h order by effective_date, sort_order), '[]') from history_events h where user_id = $1", person),
        await app.Kit.ScalarTextAsync("select coalesce(jsonb_agg(o order by id), '[]') from other_income o where user_id = $1", person),
        await app.Kit.ScalarTextAsync("select count(*) from account_audit where user_id = $1", person));
}
