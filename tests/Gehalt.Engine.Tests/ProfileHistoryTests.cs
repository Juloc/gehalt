using System.Text.Json.Nodes;

namespace Gehalt.Engine.Tests;

/// <summary>
/// The history cases of FullWorth's CompensationHistoryIntegrationTests and CompensationTimelineCompanyCarTests,
/// same inputs and same expected numbers, but against <see cref="ProfileHistory"/> without a database or web host:
/// the rows are made here, the way the store would write them.
/// </summary>
public sealed class ProfileHistoryTests
{
    private static readonly Guid Owner = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid OtherOwner = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly CompanyCarInput Car = new(Enabled: true, ListPrice: 50_000m, OneWayCommuteKm: 20m);

    // ---- history (CompensationHistoryIntegrationTests) ----

    [Fact]
    public void EarlierSalaryCorrectionFlowsThroughLaterTaxEvent()
    {
        var rows = new List<RawHistoryRow>();
        var baseline = Create(rows, new DateOnly(2024, 1, 1), "salary", "Startgehalt", Profile(50_000m));
        Create(rows, new DateOnly(2025, 1, 1), "tax", "Steuerklasse IV", Profile(50_000m) with { TaxClass = 4, TaxClass4Factor = 0.9m });

        Update(rows, baseline.Id, new DateOnly(2024, 1, 1), "Startgehalt korrigiert", Profile(52_000m));

        var taxEvent = Assert.Single(ProfileHistory.BuildEntries(rows, Owner), x => x.EventType == "tax");
        Assert.Equal(52_000m, taxEvent.ResolvedProfile.AnnualGross);
        Assert.Equal(4, taxEvent.ResolvedProfile.TaxClass);
        Assert.Equal(0.9m, taxEvent.ResolvedProfile.TaxClass4Factor);
    }

    [Fact]
    public void TheFirstEventCanBeEdited_WhenASecondEventHasTheSameDate()
    {
        // Fails without the fix: the state before A was resolved from B alone, B's diff patch met nothing and
        // DeserializeProfile threw "Name is required".
        var rows = new List<RawHistoryRow>();
        var first = Create(rows, new DateOnly(2024, 1, 1), "salary", "Start", Profile(50_000m));
        Create(rows, new DateOnly(2024, 1, 1), "tax", "Steuerklasse IV", Profile(50_000m) with { TaxClass = 4 });

        var update = ProfileHistory.UpdatePatch(rows, Owner, first.Id, new DateOnly(2024, 1, 1), Profile(52_000m));

        Assert.NotNull(update);
        var patch = update.Patch;
        Assert.Null(update.Promotion);
        Assert.NotNull(patch["name"]);
        Assert.Equal(52_000m, patch["annualGross"]!.GetValue<decimal>());
        Update(rows, first.Id, new DateOnly(2024, 1, 1), "Start", Profile(52_000m));
        var entries = ProfileHistory.BuildEntries(rows, Owner);
        Assert.Equal(first.Id, entries[0].Id);
        Assert.Equal(52_000m, entries[0].ResolvedProfile.AnnualGross);
        Assert.Equal(1, entries[0].ResolvedProfile.TaxClass);
        Assert.Equal(52_000m, entries[1].ResolvedProfile.AnnualGross);
        Assert.Equal(4, entries[1].ResolvedProfile.TaxClass);
    }

    [Fact]
    public void TheFirstEventCanMoveBehindTheSecond_AndTheSecondBecomesTheBaseline()
    {
        // Fails without the promotion: the state at 2026 was read from B's bare patch {annualGross} and the
        // profile did not validate ("Name is required").
        var rows = new List<RawHistoryRow>();
        var a = Create(rows, new DateOnly(2024, 1, 1), "salary", "Start", Profile(50_000m));
        var b = Create(rows, new DateOnly(2025, 1, 1), "salary", "Raise", Profile(60_000m));
        var before = ProfileHistory.BuildEntries(rows, Owner).ToDictionary(x => x.Id, x => x.ResolvedProfile);
        Assert.Equal(["annualGross"], ProfileHistory.ChangedFields(b.Patch));

        var update = ProfileHistory.UpdatePatch(rows, Owner, a.Id, new DateOnly(2026, 1, 1), before[a.Id]);

        Assert.NotNull(update);
        Assert.NotNull(update.Promotion);
        Assert.Equal(b.Id, update.Promotion.Id);
        Assert.True(JsonNode.Parse(update.Promotion.PatchJson)!.AsObject().ContainsKey("name"), "B's patch is full");
        Assert.Equal(["annualGross"], ProfileHistory.ChangedFields(update.Patch));

        Update(rows, a.Id, new DateOnly(2026, 1, 1), "Start", before[a.Id]);
        var after = ProfileHistory.BuildEntries(rows, Owner);
        Assert.Equal([b.Id, a.Id], after.Select(x => x.Id));
        Assert.Equal(before[b.Id], after[0].ResolvedProfile);
        Assert.Equal(before[a.Id], after[1].ResolvedProfile);
    }

    [Fact]
    public void MovingTaxEventAfterRaiseDoesNotResetLaterSalary()
    {
        var rows = new List<RawHistoryRow>();
        Create(rows, new DateOnly(2024, 1, 1), "salary", "Startgehalt", Profile(50_000m));
        var tax = Create(rows, new DateOnly(2025, 1, 1), "tax", "Steuerklasse IV", Profile(50_000m) with { TaxClass = 4, TaxClass4Factor = 0.9m });
        Create(rows, new DateOnly(2026, 1, 1), "salary", "Gehaltserhöhung", Profile(60_000m) with { TaxClass = 4, TaxClass4Factor = 0.9m });

        var taxEntry = ProfileHistory.BuildEntries(rows, Owner).Single(x => x.Id == tax.Id);
        Update(rows, tax.Id, new DateOnly(2026, 6, 1), "Steuerklasse IV verschoben", taxEntry.ResolvedProfile);

        var moved = Assert.Single(ProfileHistory.BuildEntries(rows, Owner), x => x.Id == tax.Id);
        Assert.Equal(new DateOnly(2026, 6, 1), moved.EffectiveDate);
        Assert.Equal(60_000m, moved.ResolvedProfile.AnnualGross);
        Assert.Equal(4, moved.ResolvedProfile.TaxClass);
    }

    [Fact]
    public void DeletingFirstBaselinePromotesNextEventToValidBaseline()
    {
        var rows = new List<RawHistoryRow>();
        var baseline = Create(rows, new DateOnly(2024, 1, 1), "salary", "Startgehalt", Profile(50_000m));
        var tax = Create(rows, new DateOnly(2025, 1, 1), "tax", "Steuerklasse IV", Profile(50_000m) with { TaxClass = 4, TaxClass4Factor = 0.9m });

        var promotion = ProfileHistory.PromotionOnDelete(rows, Owner, baseline.Id);
        Assert.NotNull(promotion);
        Assert.Equal(tax.Id, promotion.Id);
        rows.RemoveAll(x => x.Id == baseline.Id);
        rows[rows.FindIndex(x => x.Id == promotion.Id)] = tax with { Patch = JsonNode.Parse(promotion.PatchJson)! };

        var remaining = Assert.Single(ProfileHistory.BuildEntries(rows, Owner));
        Assert.Equal(tax.Id, remaining.Id);
        Assert.Equal(50_000m, remaining.ResolvedProfile.AnnualGross);
        Assert.Equal(4, remaining.ResolvedProfile.TaxClass);
        Assert.True(remaining.ChangedFields.Count > 1);
    }

    [Fact]
    public void TimelineIncludesInflationAndAnnualCompensationMetrics()
    {
        var rows = new List<RawHistoryRow>();
        Create(rows, new DateOnly(2023, 1, 1), "salary", "Startgehalt", Profile(50_000m));
        Create(rows, new DateOnly(2026, 1, 1), "salary", "Gehaltserhöhung", Profile(55_000m));

        var timeline = ProfileHistory.BuildTimeline([new HistoryChain(Owner, rows)], new DateOnly(2023, 1, 1), new DateOnly(2026, 7, 31), new DateOnly(2026, 12, 11));

        Assert.NotNull(timeline.Summary);
        Assert.True(timeline.Points.Count > 3);
        // Von Hand: CPI Jahresschnitt 2023 116,7 -> Juli 2026 125,6 = +7,63 %; Kaufkraft von 50.000 EUR:
        // 50.000 x 125,6 / 116,7 = 53.813,20 EUR; nominal 50.000 -> 55.000 = +10,00 %; real 55.000 / 53.813,20 - 1 = +2,21 %.
        Assert.Equal(7.63m, timeline.Summary.InflationPercent);
        Assert.Equal(53_813.20m, timeline.Summary.PurchasingPowerMaintenanceGrossAnnual);
        Assert.Equal(10.00m, timeline.Summary.NominalChangePercent);
        Assert.Equal(2.21m, timeline.Summary.RealChangePercent);
        Assert.True(timeline.Points[^1].TaxesAnnual >= 0m);
        Assert.True(timeline.Points[^1].EmployerTotalCostAnnual > timeline.Points[^1].ContractualGrossAnnual);
    }

    [Fact]
    public void TheTimelineEndsToday_WhenNoEndIsGiven()
    {
        var rows = new List<RawHistoryRow>();
        Create(rows, new DateOnly(2025, 1, 1), "salary", "Start", Profile(50_000m));

        var timeline = ProfileHistory.BuildTimeline([new HistoryChain(Owner, rows)], null, null, new DateOnly(2026, 3, 15));

        Assert.Equal(new DateOnly(2026, 3, 15), timeline.To);
        Assert.Equal(new DateOnly(2026, 3, 15), timeline.Points[^1].Date);
    }

    [Fact]
    public void PromotionOnDelete_IsNullForASingleRowAndForARowThatIsNotFirst()
    {
        var rows = new List<RawHistoryRow>();
        var only = Create(rows, new DateOnly(2024, 1, 1), "salary", "Start", Profile(50_000m));
        Assert.Null(ProfileHistory.PromotionOnDelete(rows, Owner, only.Id));

        var second = Create(rows, new DateOnly(2025, 1, 1), "salary", "Raise", Profile(55_000m));
        Assert.Null(ProfileHistory.PromotionOnDelete(rows, Owner, second.Id));
        Assert.Null(ProfileHistory.PromotionOnDelete(rows, Owner, Guid.NewGuid()));
    }

    [Fact]
    public void ATimelineThatStartsInsideTheHistory_UsesTheProfileInForceAsBaseline()
    {
        var rows = new List<RawHistoryRow>();
        Create(rows, new DateOnly(2024, 1, 1), "salary", "Start", Profile(50_000m));
        Create(rows, new DateOnly(2025, 1, 1), "salary", "Raise", Profile(60_000m));

        var timeline = ProfileHistory.BuildTimeline(
            [new HistoryChain(Owner, rows)], new DateOnly(2025, 6, 1), new DateOnly(2025, 12, 1), new DateOnly(2026, 12, 11));

        Assert.Empty(timeline.Events);
        Assert.Equal(60_000m, timeline.Summary!.BaselineGrossAnnual);
        Assert.Equal(0m, timeline.Summary.NominalChangePercent);
        Assert.Equal(new DateOnly(2025, 6, 1), timeline.Points[0].Date);
    }

    // ---- household timeline ----

    [Fact]
    public void TwoEqualChains_DoubleTheYearlyFigures_ButNotTheRates()
    {
        // Fails without the fix: the value per working hour and the marginal net of the next 100 gross were summed
        // over the chains, so two equal chains showed double of both.
        var one = new List<RawHistoryRow>();
        var two = new List<RawHistoryRow>();
        Create(one, new DateOnly(2025, 1, 1), "salary", "Start", Profile(50_000m));
        Create(two, new DateOnly(2025, 1, 1), "salary", "Start", Profile(50_000m));
        var from = new DateOnly(2025, 1, 1);
        var to = new DateOnly(2025, 6, 1);
        var today = new DateOnly(2026, 12, 11);

        var single = ProfileHistory.BuildTimeline([new HistoryChain(Owner, one)], from, to, today).Points[^1];
        var household = ProfileHistory.BuildTimeline(
            [new HistoryChain(Owner, one), new HistoryChain(OtherOwner, two)], from, to, today).Points[^1];

        Assert.Equal(single.EffectiveNetValuePerWorkingHour, household.EffectiveNetValuePerWorkingHour);
        Assert.Equal(single.MarginalNetFromNext100Gross, household.MarginalNetFromNext100Gross);
        Assert.True(household.MarginalNetFromNext100Gross < 100m);
        Assert.Equal(2m * single.ContractualGrossAnnual, household.ContractualGrossAnnual);
        Assert.Equal(2m * single.FullWorthCompensationValueAnnual, household.FullWorthCompensationValueAnnual);
    }

    [Fact]
    public void EachEventCarriesTheOwnerOfItsOwnChain()
    {
        // Fails without the fix: every entry of a household timeline was stamped with the one owner id passed in.
        var one = new List<RawHistoryRow>();
        var two = new List<RawHistoryRow>();
        Create(one, new DateOnly(2025, 1, 1), "salary", "Start", Profile(50_000m));
        Create(two, new DateOnly(2025, 2, 1), "salary", "Start", Profile(40_000m));

        var timeline = ProfileHistory.BuildTimeline(
            [new HistoryChain(Owner, one), new HistoryChain(OtherOwner, two)], null, new DateOnly(2025, 6, 1), new DateOnly(2026, 12, 11));

        Assert.Equal([Owner, OtherOwner], timeline.Events.Select(x => x.OwnerId));
    }

    [Fact]
    public void AnEmptyHistory_GivesNoPointsAndNoSummary()
    {
        var timeline = ProfileHistory.BuildTimeline([], null, null, new DateOnly(2026, 3, 15));

        Assert.Empty(timeline.Points);
        Assert.Empty(timeline.Events);
        Assert.Null(timeline.Summary);
        Assert.Equal(new DateOnly(2026, 3, 15), timeline.To);
    }

    [Fact]
    public void DatesOutsideThePriceIndexAreMarked()
    {
        // Fails without the fix: before 2018 and after July 2026 the index repeats its edge value (0 % inflation)
        // and nothing said so.
        var rows = new List<RawHistoryRow>();
        Create(rows, new DateOnly(2015, 1, 1), "salary", "Start", Profile(50_000m));
        var early = ProfileHistory.BuildTimeline([new HistoryChain(Owner, rows)], new DateOnly(2015, 1, 1), new DateOnly(2018, 6, 1), new DateOnly(2026, 12, 11));
        Assert.True(early.Summary!.InflationOutsideIndex);
        Assert.All(early.Points, p => Assert.True(p.InflationOutsideIndex));

        var inside = ProfileHistory.BuildTimeline([new HistoryChain(Owner, rows)], new DateOnly(2018, 1, 1), new DateOnly(2026, 7, 31), new DateOnly(2026, 12, 11));
        Assert.False(inside.Summary!.InflationOutsideIndex);
        Assert.All(inside.Points, p => Assert.False(p.InflationOutsideIndex));
        Assert.Equal(new DateOnly(2018, 1, 1), inside.Summary.IndexKnownFrom);
        Assert.Equal(new DateOnly(2026, 7, 31), inside.Summary.IndexKnownUntil);

        var late = ProfileHistory.BuildTimeline([new HistoryChain(Owner, rows)], new DateOnly(2025, 1, 1), new DateOnly(2027, 1, 1), new DateOnly(2026, 12, 11));
        Assert.True(late.Summary!.InflationOutsideIndex);
        Assert.True(late.Summary.IndexKnownUntil < late.Summary.CurrentDate);
        Assert.False(late.Points.First(p => p.Date == new DateOnly(2026, 7, 1)).InflationOutsideIndex);
        Assert.True(late.Points[^1].InflationOutsideIndex);
    }

    // ---- company car (CompensationTimelineCompanyCarTests) ----

    [Fact]
    public void The_taxable_car_benefit_is_counted_on_the_gross()
    {
        var rows = new List<RawHistoryRow>();
        Create(rows, new DateOnly(2025, 1, 1), "salary", "Stand 2025", Profile(60_000m) with { CompanyCar = Car });

        var point = Timeline(rows).Points[^1];

        Assert.True(point.CompanyCarTaxableBenefitAnnual > 0m, "the 1 % rule plus the commute is a real benefit");
        Assert.Equal(60_000m, point.ContractualGrossAnnual);
        Assert.Equal(point.ContractualGrossAnnual + point.CompanyCarTaxableBenefitAnnual, point.GrossIncludingCompanyCarAnnual);
    }

    [Fact]
    public void Without_a_car_the_gross_is_unchanged()
    {
        var rows = new List<RawHistoryRow>();
        Create(rows, new DateOnly(2025, 1, 1), "salary", "Stand 2025", Profile(60_000m));

        var timeline = Timeline(rows);
        var point = timeline.Points[^1];

        Assert.Equal(0m, point.CompanyCarTaxableBenefitAnnual);
        Assert.Equal(point.ContractualGrossAnnual, point.GrossIncludingCompanyCarAnnual);
        Assert.Equal(0m, timeline.Summary!.CurrentCompanyCarTaxableBenefitAnnual);
    }

    [Fact]
    public void Getting_a_car_on_an_unchanged_salary_shows_as_a_gross_increase()
    {
        var rows = new List<RawHistoryRow>();
        Create(rows, new DateOnly(2024, 1, 1), "salary", "Stand 2024", Profile(60_000m));
        Create(rows, new DateOnly(2025, 1, 1), "salary", "Stand 2025", Profile(60_000m) with { CompanyCar = Car });

        var timeline = Timeline(rows);

        Assert.Equal(60_000m, timeline.Summary!.BaselineGrossAnnual);
        Assert.True(timeline.Summary.CurrentGrossAnnual > 60_000m, $"gross including the car should have risen, got {timeline.Summary.CurrentGrossAnnual}");
        Assert.True(timeline.Summary.NominalChangePercent > 0m, $"the nominal change must see it too, got {timeline.Summary.NominalChangePercent}");
        Assert.Equal(timeline.Summary.CurrentGrossAnnual - 60_000m, timeline.Summary.CurrentCompanyCarTaxableBenefitAnnual);
    }

    [Fact]
    public void A_car_present_from_the_start_is_part_of_the_baseline()
    {
        var rows = new List<RawHistoryRow>();
        Create(rows, new DateOnly(2024, 1, 1), "salary", "Stand 2024", Profile(60_000m) with { CompanyCar = Car });
        Create(rows, new DateOnly(2025, 1, 1), "salary", "Stand 2025", Profile(60_000m) with { CompanyCar = Car });

        var timeline = Timeline(rows);

        Assert.True(timeline.Summary!.BaselineGrossAnnual > 60_000m, "the baseline includes the car");
        Assert.Equal(0m, timeline.Summary.NominalChangePercent);
    }

    // ---- helpers: what the store does with the pure methods ----

    private static ProfileTimeline Timeline(List<RawHistoryRow> rows) =>
        ProfileHistory.BuildTimeline([new HistoryChain(Owner, rows)], new DateOnly(2024, 1, 1), new DateOnly(2025, 12, 31), new DateOnly(2026, 12, 11));

    private static RawHistoryRow Create(List<RawHistoryRow> rows, DateOnly date, string type, string title, CompensationProfileInput profile)
    {
        var patch = ProfileHistory.CreatePatch(rows, date, profile);
        var sequence = rows.Where(x => x.EffectiveDate == date).Select(x => x.Sequence).DefaultIfEmpty(0).Max() + 1;
        var now = new DateTimeOffset(2026, 12, 11, 0, 0, 0, TimeSpan.Zero).AddSeconds(rows.Count);
        var row = new RawHistoryRow(Guid.NewGuid(), date, sequence, type, title, null, patch, now, now);
        rows.Add(row);
        return row;
    }

    private static void Update(List<RawHistoryRow> rows, Guid id, DateOnly date, string title, CompensationProfileInput profile)
    {
        var update = ProfileHistory.UpdatePatch(rows, Owner, id, date, profile);
        Assert.NotNull(update);
        var patch = update.Patch;
        if (update.Promotion is { } promotion)
        {
            var at = rows.FindIndex(x => x.Id == promotion.Id);
            rows[at] = rows[at] with { Patch = JsonNode.Parse(promotion.PatchJson)! };
        }
        var index = rows.FindIndex(x => x.Id == id);
        // As the store does: an unchanged date keeps the place, a new date goes behind the events of that date.
        var sequence = rows[index].EffectiveDate == date
            ? rows[index].Sequence
            : rows.Where(x => x.EffectiveDate == date && x.Id != id).Select(x => x.Sequence).DefaultIfEmpty(0).Max() + 1;
        rows[index] = rows[index] with { EffectiveDate = date, Sequence = sequence, Title = title, Patch = patch };
    }

    private static CompensationProfileInput Profile(decimal gross) => new(
        Name: "Historie",
        AnnualGross: gross,
        GrossInputMode: "annual",
        SalaryPaymentsPerYear: 12,
        TaxClass: 1,
        StateCode: "BW",
        ChildrenUnder25: 0,
        Age: 30,
        ChildlessCareSurcharge: true,
        HealthInsuranceAdditionalRatePercent: 2.9m,
        WeeklyHours: 40m,
        VacationDays: 30);
}
