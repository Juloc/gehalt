using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Gehalt.Engine;

namespace Gehalt.Tests;

/// <summary>The salary services through their JSON doors: the audit row of each write, the engine's refusal, the months, the next salary and the promotion on delete.</summary>
public class SalaryServiceTests(SalaryApp app) : IClassFixture<SalaryApp>
{
    private static readonly CompensationProfileInput Profile = new("Test", 71234m, AnnualBonus: 4711m);

    private async Task<int> AuditCountAsync(Guid person) => int.Parse((await app.Kit.ScalarTextAsync("select count(*) from account_audit where user_id = $1", person))!);

    [Fact]
    public async Task Each_write_leaves_exactly_one_audit_row_without_an_amount()
    {
        var p = await app.PersonAsync("Audit");
        var count = await AuditCountAsync(p.Id);
        async Task One(string action, Func<Task> write)
        {
            await write();
            Assert.Equal(++count, await AuditCountAsync(p.Id));
            Assert.Equal(action, await app.Kit.ScalarTextAsync("select event from account_audit where user_id = $1 order by id desc limit 1", p.Id));
        }
        Guid ev = default, other = default;
        await One("profile.updated", () => p.OkAsync("PUT", "/api/salary/profile", new { profile = SalaryApp.Json(Profile), payDay = 28 }));
        await One("history.added", async () => ev = await p.AddEventAsync("2026-01-01", Profile));
        await One("history.updated", () => p.OkAsync("PUT", $"/api/salary/history/{ev}", new { effectiveDate = "2026-01-01", eventType = "salary", title = "Raise", profile = SalaryApp.Json(Profile with { AnnualGross = 73000.55m }) }));
        await One("other_income.added", async () => other = (await p.AddOtherAsync("Private Rente", 1234.56m)).GetGuid());
        await One("other_income.updated", () => p.OkAsync("PUT", $"/api/salary/other-income/{other}", new { incomeType = "private-rente", monthlyAmount = 1300.99m, validFrom = "2026-01-01" }));
        await One("other_income.deleted", () => p.OkAsync("DELETE", $"/api/salary/other-income/{other}"));
        await One("history.deleted", () => p.OkAsync("DELETE", $"/api/salary/history/{ev}"));

        // no amount in any detail (the figures used above: 71234, 4711, 73000.55, 1234.56, 1300.99)
        var details = await app.Kit.ScalarTextAsync("select string_agg(detail, ' ') from account_audit where user_id = $1", p.Id);
        Assert.DoesNotMatch(new Regex(@"71234|4711|73000|1234|1300"), Regex.Replace(details!, @"id=[0-9a-f-]{36}", ""));        // the ids are random
    }

    [Fact]
    public async Task A_write_and_its_audit_line_commit_together()
    {
        var p = await app.PersonAsync("Atomic");
        await app.Kit.ScalarTextAsync("create function refuse_line() returns trigger language plpgsql as 'begin raise exception ''no line''; end'");
        await app.Kit.ScalarTextAsync("create trigger refuse_line before insert on account_audit for each row when (new.user_name = 'Atomic') execute function refuse_line()");
        try
        {
            using var response = await p.SendAsync("POST", "/api/salary/other-income", new { incomeType = "kindergeld", monthlyAmount = 1m, validFrom = "2026-01-01" });
            Assert.False(response.IsSuccessStatusCode);
            Assert.Equal("0", await app.Kit.ScalarTextAsync("select count(*) from other_income where user_id = $1", p.Id));
        }
        finally
        {
            await app.Kit.ScalarTextAsync("drop trigger refuse_line on account_audit");
        }
    }

    [Fact]
    public async Task A_refused_write_leaves_no_audit_row()
    {
        var p = await app.PersonAsync("Refused");
        var (status, code, fields) = await p.FailAsync("PUT", "/api/salary/profile", new { profile = SalaryApp.Json(Profile with { AnnualGross = -1m }) });
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("profile.invalid", code);
        Assert.True(fields.TryGetProperty("annualGross", out _));
        Assert.Equal(0, await AuditCountAsync(p.Id));
        Assert.False((await p.OkAsync("GET", "/api/salary/profile")).TryGetProperty("profile", out _));        // nothing was stored (the door writes no null)
        Assert.Equal("profile.invalid", (await p.FailAsync("PUT", "/api/salary/profile", new { profile = SalaryApp.Json(Profile with { TaxClass = 9 }) })).Code);
        Assert.Equal("history.profile_invalid", (await p.FailAsync("POST", "/api/salary/history", new { effectiveDate = "2026-01-01", eventType = "salary", title = "x", profile = SalaryApp.Json(Profile with { AnnualGross = -5m }) })).Code);
        Assert.Equal("invalid", (await p.FailAsync("POST", "/api/salary/history", new { effectiveDate = "2026-01-01", eventType = "nonsense", title = "", profile = SalaryApp.Json(Profile) })).Code);
        Assert.Equal(0, await AuditCountAsync(p.Id));
    }

    [Fact]
    public async Task The_months_of_a_year_add_up_to_the_engines_annual_net()
    {
        var p = await app.PersonAsync("Months");
        Assert.Equal(0, (await p.OkAsync("GET", "/api/salary/months?year=2026")).GetArrayLength());        // no profile in force
        await p.AddEventAsync("2026-01-01", Profile);
        var months = (await p.OkAsync("GET", "/api/salary/months?year=2026")).EnumerateArray().ToList();
        Assert.Equal(12, months.Count);
        Assert.All(months, m => Assert.Equal("computed", m.GetProperty("source").GetString()));
        var annual = GermanCompensationCalculator.Calculate(Profile with { TaxYear = 2026 });
        Assert.Equal(annual.EstimatedCashNetAnnual, months.Sum(m => m.GetProperty("net").GetDecimal()));
        Assert.Equal(annual.CashGrossAnnual, months.Sum(m => m.GetProperty("gross").GetDecimal()));
        Assert.Equal("invalid", (await p.FailAsync("GET", "/api/salary/months?year=1800")).Code);
    }

    [Fact]
    public async Task A_raise_in_April_shows_from_April()
    {
        var p = await app.PersonAsync("April");
        var before = new CompensationProfileInput("Test", 60000m);
        await p.AddEventAsync("2025-01-01", before, "job", "Start");
        await p.AddEventAsync("2026-04-01", before with { AnnualGross = 64800m }, title: "Raise");
        var months = (await p.OkAsync("GET", "/api/salary/months?year=2026")).EnumerateArray().ToList();
        Assert.Equal(12, months.Count);
        Assert.All(months.Take(3), m => Assert.Equal(5000m, m.GetProperty("gross").GetDecimal()));
        Assert.All(months.Skip(3), m => Assert.Equal(5400m, m.GetProperty("gross").GetDecimal()));
        var april = months[3];
        Assert.Equal(1, april.GetProperty("change").GetInt32());
        var why = april.GetProperty("why")[0];
        Assert.Equal("event", why.GetProperty("kind").GetString());
        Assert.Equal(8m, why.GetProperty("percent").GetDecimal());
        Assert.Equal("same", months[4].GetProperty("why")[0].GetProperty("kind").GetString());
        Assert.All(months, m => Assert.Equal(m.GetProperty("net").GetDecimal(),
            m.GetProperty("gross").GetDecimal() - m.GetProperty("taxes").GetDecimal() - m.GetProperty("socialInsurance").GetDecimal() - m.GetProperty("pension").GetDecimal() - m.GetProperty("other").GetDecimal()));
        // a year the history starts in the middle of has only its months with a profile
        Assert.Equal(12, (await p.OkAsync("GET", "/api/salary/months?year=2025")).GetArrayLength());
        Assert.Equal(0, (await p.OkAsync("GET", "/api/salary/months?year=2024")).GetArrayLength());
    }

    [Fact]
    public async Task The_next_salary_needs_a_pay_day_and_a_profile()
    {
        var p = await app.PersonAsync("Next");
        var none = await p.OkAsync("GET", "/api/salary/next");
        Assert.False(none.TryGetProperty("date", out _) || none.TryGetProperty("net", out _));        // nothing saved: null, so not written
        Assert.Equal("computed", none.GetProperty("source").GetString());

        await p.OkAsync("PUT", "/api/salary/profile", new { profile = SalaryApp.Json(Profile) });        // a profile but no pay day
        Assert.False((await p.OkAsync("GET", "/api/salary/next")).TryGetProperty("date", out _));

        await p.OkAsync("PUT", "/api/salary/profile", new { profile = SalaryApp.Json(Profile), payDay = 28 });
        var next = await p.OkAsync("GET", "/api/salary/next");
        var date = DateOnly.Parse(next.GetProperty("date").GetString()!);
        Assert.True(date >= DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)));
        Assert.NotEqual(DayOfWeek.Saturday, date.DayOfWeek);
        Assert.NotEqual(DayOfWeek.Sunday, date.DayOfWeek);
        Assert.Equal(GermanCompensationCalculator.Calculate(Profile with { TaxYear = date.Year }).EstimatedCashNetMonthly, next.GetProperty("net").GetDecimal());
        Assert.Equal("invalid", (await p.FailAsync("PUT", "/api/salary/profile", new { profile = SalaryApp.Json(Profile), payDay = 32 })).Code);
    }

    [Fact]
    public async Task Deleting_the_first_event_makes_the_next_one_the_baseline()
    {
        var p = await app.PersonAsync("Promote");
        var first = await p.AddEventAsync("2024-01-01", new CompensationProfileInput("Test", 50000m));
        var second = await p.AddEventAsync("2025-01-01", new CompensationProfileInput("Test", 60000m));
        var patch = JsonNode.Parse((await app.Kit.ScalarTextAsync("select patch::text from history_events where id = $1", second))!)!.AsObject();
        Assert.Single(patch);                       // only the raise: the name stays the baseline's
        Assert.Equal(60000m, patch["annualGross"]!.GetValue<decimal>());

        await p.OkAsync("DELETE", $"/api/salary/history/{first}");
        var after = JsonNode.Parse((await app.Kit.ScalarTextAsync("select patch::text from history_events where id = $1", second))!)!.AsObject();
        Assert.Equal("Test", after["name"]!.GetValue<string>());        // the full patch now
        Assert.Equal(60000m, after["annualGross"]!.GetValue<decimal>());
        var entries = (await p.OkAsync("GET", "/api/salary/history")).EnumerateArray().ToList();
        Assert.Single(entries);
        Assert.Equal(60000m, entries[0].GetProperty("profile").GetProperty("annualGross").GetDecimal());
        Assert.Equal(2025, entries[0].GetProperty("rulesTaxYear").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await p.FailAsync("DELETE", $"/api/salary/history/{first}")).Status);        // gone
    }

    [Fact]
    public async Task A_write_that_would_break_a_later_event_is_refused()
    {
        var p = await app.PersonAsync("Chain");
        var a = new CompensationProfileInput("Test", 50000m, EmploymentStart: new DateOnly(2020, 1, 1));
        var first = await p.AddEventAsync("2024-01-01", a);
        await p.AddEventAsync("2026-01-01", a with { EmploymentEnd = new DateOnly(2026, 6, 30) });
        var late = SalaryApp.Json(a with { EmploymentStart = new DateOnly(2027, 1, 1) });
        Assert.Equal("history.profile_invalid", (await p.FailAsync("PUT", $"/api/salary/history/{first}", new { effectiveDate = "2024-01-01", eventType = "job", title = "Late start", profile = late })).Code);
        Assert.Equal("history.profile_invalid", (await p.FailAsync("POST", "/api/salary/history", new { effectiveDate = "2025-01-01", eventType = "job", title = "Late start", profile = late })).Code);
        Assert.Equal(2, (await p.OkAsync("GET", "/api/salary/history")).GetArrayLength());
    }

    [Fact]
    public async Task A_delete_that_would_break_a_later_event_is_refused()
    {
        var p = await app.PersonAsync("ChainDelete");
        var a = new CompensationProfileInput("Test", 50000m, EmploymentStart: new DateOnly(2020, 1, 1));
        var earlier = a with { EmploymentStart = new DateOnly(2018, 1, 1) };
        await p.AddEventAsync("2024-01-01", a);
        var middle = await p.AddEventAsync("2025-01-01", earlier);
        await p.AddEventAsync("2026-01-01", earlier with { EmploymentEnd = new DateOnly(2019, 6, 30) });
        Assert.Equal("history.profile_invalid", (await p.FailAsync("DELETE", $"/api/salary/history/{middle}")).Code);
        Assert.Equal(3, (await p.OkAsync("GET", "/api/salary/history")).GetArrayLength());
    }

    [Fact]
    public async Task An_edit_without_a_new_date_keeps_the_place_among_the_events_of_a_day()
    {
        var p = await app.PersonAsync("SameDay");
        var z = new CompensationProfileInput("Test", 50000m);
        var baseline = await p.AddEventAsync("2025-01-01", z);
        var a = await p.AddEventAsync("2026-01-01", z with { AnnualGross = 60000m }, title: "A");
        var b = await p.AddEventAsync("2026-01-01", z with { AnnualGross = 70000m }, title: "B");
        await p.OkAsync("PUT", $"/api/salary/history/{a}", new { effectiveDate = "2026-01-01", eventType = "salary", title = "A renamed", profile = SalaryApp.Json(z with { AnnualGross = 60000m }) });
        var entries = (await p.OkAsync("GET", "/api/salary/history")).EnumerateArray().ToList();
        Assert.Equal([baseline, a, b], entries.Select(e => e.GetProperty("id").GetGuid()));
        Assert.Equal(70000m, entries[^1].GetProperty("profile").GetProperty("annualGross").GetDecimal());

        // the first event of the chain with a second on the same day
        var q = await app.PersonAsync("SameDayFirst");
        var first = await q.AddEventAsync("2026-01-01", z);
        var second = await q.AddEventAsync("2026-01-01", z with { AnnualGross = 60000m });
        await q.OkAsync("PUT", $"/api/salary/history/{first}", new { effectiveDate = "2026-01-01", eventType = "salary", title = "Start", profile = SalaryApp.Json(z) });
        var own = (await q.OkAsync("GET", "/api/salary/history")).EnumerateArray().ToList();
        Assert.Equal([first, second], own.Select(e => e.GetProperty("id").GetGuid()));
        Assert.Equal(60000m, own[^1].GetProperty("profile").GetProperty("annualGross").GetDecimal());
    }

    [Fact]
    public async Task A_tax_year_of_the_client_is_not_stored()
    {
        var p = await app.PersonAsync("Year");
        var chosen = new CompensationProfileInput("Test", 50000m, TaxYear: 2020);
        var id = await p.AddEventAsync("2026-01-01", chosen);
        Assert.Null(JsonNode.Parse((await app.Kit.ScalarTextAsync("select patch::text from history_events where id = $1", id))!)!["taxYear"]);
        Assert.Equal(2026, (await p.OkAsync("GET", "/api/salary/history"))[0].GetProperty("rulesTaxYear").GetInt32());
        await p.OkAsync("PUT", $"/api/salary/history/{id}", new { effectiveDate = "2026-01-01", eventType = "salary", title = "x", profile = SalaryApp.Json(chosen) });
        Assert.Equal(2026, (await p.OkAsync("GET", "/api/salary/history"))[0].GetProperty("rulesTaxYear").GetInt32());
        await p.OkAsync("PUT", "/api/salary/profile", new { profile = SalaryApp.Json(chosen) });
        Assert.Null(await app.Kit.ScalarTextAsync("select payload->>'taxYear' from profiles where user_id = $1", p.Id));
    }

    [Fact]
    public async Task The_first_event_can_move_behind_the_second()
    {
        var p = await app.PersonAsync("Move");
        var a = new CompensationProfileInput("Test", 50000m);
        var first = await p.AddEventAsync("2024-01-01", a);
        var second = await p.AddEventAsync("2025-01-01", a with { AnnualGross = 60000m });
        var before = (await p.OkAsync("GET", "/api/salary/history")).EnumerateArray().ToDictionary(e => e.GetProperty("id").GetGuid(), e => e.GetProperty("profile").GetRawText());
        await p.OkAsync("PUT", $"/api/salary/history/{first}", new { effectiveDate = "2026-01-01", eventType = "salary", title = "Moved", profile = SalaryApp.Json(a) });

        async Task<JsonObject> PatchAsync(Guid id) => JsonNode.Parse((await app.Kit.ScalarTextAsync("select patch::text from history_events where id = $1", id))!)!.AsObject();
        Assert.Equal("Test", (await PatchAsync(second))["name"]!.GetValue<string>());        // the full patch of the new baseline
        var moved = await PatchAsync(first);
        Assert.Equal(["annualGross"], moved.Select(x => x.Key));
        var after = (await p.OkAsync("GET", "/api/salary/history")).EnumerateArray().ToList();
        Assert.Equal([second, first], after.Select(e => e.GetProperty("id").GetGuid()));
        Assert.All(after, e => Assert.Equal(before[e.GetProperty("id").GetGuid()], e.GetProperty("profile").GetRawText()));
    }

    [Fact]
    public async Task The_timeline_names_the_rules_year_and_the_price_data()
    {
        var p = await app.PersonAsync("Timeline");
        await p.AddEventAsync("2022-01-01", new CompensationProfileInput("Test", 50000m));
        await p.AddEventAsync("2025-01-01", new CompensationProfileInput("Test", 60000m));
        var timeline = await p.OkAsync("GET", "/api/salary/timeline?from=2022-01-01&to=2026-01-01");
        var points = timeline.GetProperty("points").EnumerateArray().ToList();
        Assert.True(points.Count >= 2);
        Assert.Equal(2022, points[0].GetProperty("rulesTaxYear").GetInt32());
        Assert.Equal(InflationIndex.DataAsOf, timeline.GetProperty("inflationDataAsOf").GetString());
        Assert.Equal("invalid", (await p.FailAsync("GET", "/api/salary/timeline?from=2026-01-01&to=2022-01-01")).Code);
    }

    [Fact]
    public async Task The_timeline_has_bounds()
    {
        var p = await app.PersonAsync("Bounds");
        await p.AddEventAsync("2025-01-01", new CompensationProfileInput("Test", 50000m));
        var to = await p.FailAsync("GET", "/api/salary/timeline?to=9000-01-01");
        Assert.Equal("invalid", to.Code);
        Assert.True(to.Fields.TryGetProperty("to", out _));
        var from = await p.FailAsync("GET", "/api/salary/timeline?from=0001-01-01");
        Assert.Equal("invalid", from.Code);
        Assert.True(from.Fields.TryGetProperty("from", out _));
    }

    [Fact]
    public async Task Other_income_is_folded_to_a_kind_and_checked()
    {
        var p = await app.PersonAsync("Other");
        await p.AddOtherAsync("Private Rente", 100m);
        var row = (await p.OkAsync("GET", "/api/salary/other-income"))[0];
        Assert.Equal("private-rente", row.GetProperty("incomeType").GetString());
        Assert.Equal(1200m, row.GetProperty("annualAmount").GetDecimal());
        Assert.Equal("invalid", (await p.FailAsync("POST", "/api/salary/other-income", new { incomeType = "x", monthlyAmount = -1m, validFrom = "2026-01-01" })).Code);
        Assert.Equal("invalid", (await p.FailAsync("POST", "/api/salary/other-income", new { incomeType = "x", monthlyAmount = 1m, validFrom = "2026-02-01", validTo = "2026-01-01" })).Code);
    }

    [Fact]
    public async Task The_audit_never_holds_the_persons_own_words_for_a_kind()
    {
        var p = await app.PersonAsync("Words");
        var id = (await p.AddOtherAsync("Rente 1850", 100m)).GetGuid();
        await p.OkAsync("PUT", $"/api/salary/other-income/{id}", new { incomeType = "Rente 1850", monthlyAmount = 101m, validFrom = "2026-01-01" });
        var details = Regex.Replace((await app.Kit.ScalarTextAsync("select string_agg(detail, ' ') from account_audit where user_id = $1", p.Id))!, @"id=[0-9a-f-]{36}", "");
        Assert.Contains("incomeType=custom", details);
        Assert.DoesNotContain("1850", details);
        Assert.DoesNotContain("rente-1850", details);
    }

    [Fact]
    public async Task A_viewer_reads_but_does_not_write()
    {
        var viewer = await app.PersonAsync("Viewer", "viewer");
        Assert.True((await viewer.OkAsync("GET", "/api/salary/history")).ValueKind == JsonValueKind.Array);
        using var response = await viewer.SendAsync("PUT", "/api/salary/profile", new { profile = SalaryApp.Json(Profile) });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
