using System.Net;
using System.Text.Json.Nodes;
using Gehalt.Engine;

namespace Gehalt.Tests;

/// <summary>The form of a change: what it does not show stays, and a viewer can neither open nor post it.</summary>
public class SalaryPageTests(SalaryApp app) : IClassFixture<SalaryApp>
{
    private static Dictionary<string, string> Entry(string date, string gross, string title) => new()
    {
        ["effectiveDate"] = date, ["eventType"] = "salary", ["title"] = title, ["note"] = "", ["annualGross"] = gross, ["salaryPaymentsPerYear"] = "13", ["annualBonus"] = "0", ["payDay"] = "28",
        ["taxClass"] = "1", ["stateCode"] = "HE", ["childrenUnder25"] = "0", ["healthInsuranceAdditionalRatePercent"] = "2,9", ["pensionEmployee"] = "100", ["pensionEmployer"] = "20",
    };

    [Fact]
    public async Task What_the_form_does_not_show_survives_an_edit()
    {
        var p = await app.PersonAsync("Keep");
        // 71234 over 13 salaries does not divide: the monthly figure the form shows is rounded and must not change the year
        var full = new CompensationProfileInput("Test", 71234m, SalaryPaymentsPerYear: 13, StateCode: "HE", ChurchTax: false, WeeklyHours: 38m, VacationDays: 28,
            BirthDate: new DateOnly(1990, 3, 4), AnnualTaxAllowance: 1200m, ThirteenthSalaryMonth: 12,
            HealthInsuranceAdditionalRatePercent: 2.9m, OccupationalPension: new OccupationalPensionInput(100m, 20m, ProjectionYears: 22, ExpectedAnnualReturnPercent: 2m),
            CompanyCar: new CompanyCarInput(true, ListPrice: 40000m), Benefits: [new CompensationBenefitInput("Ticket", 49m, 49m)]);
        var id = await p.AddEventAsync("2026-01-01", full);

        using var response = await p.PostFormAsync($"/history/{id}", Entry("2026-01-01", "5.479,54", "Renamed"));
        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);

        var entry = (await p.OkAsync("GET", "/api/salary/history"))[0];
        Assert.Equal("Renamed", entry.GetProperty("title").GetString());
        // the door leaves nulls out, so both sides are read back into a profile and written the same way
        var stored = ProfileHistory.DeserializeProfile(JsonNode.Parse(entry.GetProperty("profile").GetRawText()));
        Assert.Equal(SalaryApp.Json(full).GetRawText(), SalaryApp.Json(stored).GetRawText());
        Assert.Equal("28", await app.Kit.ScalarTextAsync("select pay_day from profiles where user_id = $1", p.Id));
    }

    [Fact]
    public async Task A_change_to_an_old_event_leaves_the_saved_profile_at_the_one_in_force_today()
    {
        var p = await app.PersonAsync("Old");
        var first = await p.AddEventAsync("2020-01-01", new CompensationProfileInput("Test", 39000m, SalaryPaymentsPerYear: 13, StateCode: "HE"));
        using var now = await p.PostFormAsync("/history/new", Entry("2021-01-01", "5.000", "Raise"));
        Assert.Equal(HttpStatusCode.SeeOther, now.StatusCode);
        using var old = await p.PostFormAsync($"/history/{first}", Entry("2020-01-01", "3.100", "Start"));
        Assert.Equal(HttpStatusCode.SeeOther, old.StatusCode);
        Assert.Equal(65000m, (await p.OkAsync("GET", "/api/salary/profile")).GetProperty("profile").GetProperty("annualGross").GetDecimal());
    }

    [Fact]
    public async Task A_new_change_takes_the_form_over_the_profile_in_force_and_a_wrong_field_writes_nothing()
    {
        var p = await app.PersonAsync("New");
        var wrong = Entry("2026-01-01", "abc", "Start");
        using var refused = await p.PostFormAsync("/history/new", wrong);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);        // the form again, with the field named
        Assert.Equal(0, (await p.OkAsync("GET", "/api/salary/history")).GetArrayLength());

        using var saved = await p.PostFormAsync("/history/new", Entry("2026-01-01", "5.000", "Start"));
        Assert.Equal(HttpStatusCode.SeeOther, saved.StatusCode);
        var profile = (await p.OkAsync("GET", "/api/salary/history"))[0].GetProperty("profile");
        Assert.Equal(65000m, profile.GetProperty("annualGross").GetDecimal());
        Assert.Equal(100m, profile.GetProperty("occupationalPension").GetProperty("employeeContributionMonthly").GetDecimal());
    }

    [Fact]
    public async Task A_viewer_cannot_open_or_post_the_form()
    {
        var viewer = await app.PersonAsync("Looks", "viewer");
        foreach (var url in new[] { "/history/new", $"/history/{Guid.NewGuid()}", $"/history/{Guid.NewGuid()}/delete" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await viewer.SendAsync("GET", url)).StatusCode);
            using var post = await viewer.PostFormAsync(url, Entry("2026-01-01", "5.000", "Nope"));
            Assert.Equal(HttpStatusCode.Forbidden, post.StatusCode);
        }
        Assert.Equal(HttpStatusCode.OK, (await viewer.SendAsync("GET", "/")).StatusCode);
        Assert.Equal(0, (await viewer.OkAsync("GET", "/api/salary/history")).GetArrayLength());
    }
}
