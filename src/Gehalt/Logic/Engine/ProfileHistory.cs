using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gehalt.Engine;

// Ported from FullWorth's CompensationHistoryStore (the pure parts). The history of a profile is a chain of JSON
// patches: each event stores only what changed, and the profile at a date is the chain applied up to that date.
// Pure on purpose: no SQL, no clock (the caller passes `today`, CODE-05), System.Text.Json only. The store of
// slice 1b loads the rows, calls these methods and writes what they return.
// Changes against FullWorth: FullWorthSpaceId is OwnerId (the person the chain belongs to); the other-income track
// of the timeline is not here (it is data from tables, added by the service in slice 1b); the create, update and
// delete decisions of the store are separate methods (CreatePatch, UpdatePatch, PromotionOnDelete) so they can be tested.

/// <summary>One stored history event: its date, its place among events of the same date, and the JSON patch.</summary>
public sealed record RawHistoryRow(
    Guid Id,
    DateOnly EffectiveDate,
    int Sequence,
    string EventType,
    string Title,
    string? Note,
    JsonNode Patch,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record ProfileHistoryDelta(
    decimal GrossAnnual,
    decimal CashNetAnnual,
    decimal EmployerCostAnnual,
    decimal FullWorthValueAnnual,
    decimal EffectiveHourlyValue,
    decimal TaxesAnnual,
    decimal SocialInsuranceAnnual);

public sealed record ProfileHistoryEntry(
    Guid Id,
    Guid OwnerId,
    DateOnly EffectiveDate,
    int Sequence,
    string EventType,
    string Title,
    string? Note,
    IReadOnlyList<string> ChangedFields,
    CompensationProfileInput ResolvedProfile,
    CompensationCalculationResult Calculation,
    ProfileHistoryDelta? DeltaFromPrevious,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record ProfileTimelinePoint(
    DateOnly Date,
    decimal ContractualGrossAnnual,
    decimal EstimatedCashNetAnnual,
    decimal FullWorthCompensationValueAnnual,
    decimal EmployerTotalCostAnnual,
    decimal EffectiveNetValuePerWorkingHour,
    decimal MarginalNetFromNext100Gross,
    decimal TaxesAnnual,
    decimal SocialInsuranceAnnual,
    decimal PersonalBenefitsValueAnnual,
    decimal CompanyCarNetCashImpactAnnual,
    // The taxable benefit in kind of a company car is part of the payroll gross, so the timeline shows it ON the gross
    // figure. ContractualGrossAnnual stays the cash gross.
    decimal CompanyCarTaxableBenefitAnnual,
    decimal GrossIncludingCompanyCarAnnual,
    decimal PurchasingPowerMaintenanceGrossAnnual,
    decimal NominalChangeFromBaselinePercent,
    decimal InflationFromBaselinePercent,
    decimal RealChangeFromBaselinePercent,
    Guid? SourceEventId,
    string? SourceEventTitle,
    // True when the baseline or this date lies outside the price index (InflationIndex.FirstKnownDate to LastKnownDate):
    // the index is repeated there, so the inflation and real-change figures of this point are not real.
    bool InflationOutsideIndex);

public sealed record ProfileTimelineSummary(
    DateOnly BaselineDate,
    DateOnly CurrentDate,
    decimal BaselineGrossAnnual,
    // Gross including the taxable company-car benefit, on the same basis as the baseline.
    decimal CurrentGrossAnnual,
    decimal CurrentCompanyCarTaxableBenefitAnnual,
    decimal CurrentNetAnnual,
    decimal CurrentFullWorthValueAnnual,
    decimal PurchasingPowerMaintenanceGrossAnnual,
    decimal NominalChangePercent,
    decimal InflationPercent,
    decimal RealChangePercent,
    // The dates the price index knows, and whether the baseline or the current date lies outside them.
    DateOnly IndexKnownFrom,
    DateOnly IndexKnownUntil,
    bool InflationOutsideIndex);

public sealed record ProfileTimeline(
    DateOnly From,
    DateOnly To,
    IReadOnlyList<ProfileHistoryEntry> Events,
    IReadOnlyList<ProfileTimelinePoint> Points,
    ProfileTimelineSummary? Summary);

/// <summary>One person's chain of history rows, with the person it belongs to (the owner of the entries made from it).</summary>
public sealed record HistoryChain(Guid OwnerId, IReadOnlyList<RawHistoryRow> Rows);

/// <summary>The row that becomes the first event when the first one is deleted, with its new full patch (JSON).</summary>
public sealed record HistoryPromotion(Guid Id, string PatchJson);

/// <summary>The result of <see cref="ProfileHistory.UpdatePatch"/>: the edited event's patch, and the row to promote to a full patch when the first event moved behind it (else null).</summary>
public sealed record HistoryPatchUpdate(JsonObject Patch, HistoryPromotion? Promotion);

public static class ProfileHistory
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // ---- what the store decides, as pure functions -------------------------------------------------------------

    /// <summary>The patch of a new event: the difference to the profile as it stands at that date (everything for the first).</summary>
    public static JsonObject CreatePatch(IReadOnlyList<RawHistoryRow> existing, DateOnly effectiveDate, CompensationProfileInput profile) =>
        BuildPatch(ResolveAtInsertion(existing, effectiveDate), profile);

    /// <summary>
    /// The patch of an edited event: only what the user changed is merged into the event's own patch, so later events
    /// keep their own changes. Returns null when the event does not exist. Throws when the result is not a valid profile.
    /// When the first event of the chain moves behind another one, that next event becomes the baseline and needs a
    /// full patch (as on delete); it comes back as <see cref="HistoryPatchUpdate.Promotion"/> and the caller writes it in
    /// the same transaction as the patch. The moved event's patch is then the difference to the promoted chain.
    /// </summary>
    public static HistoryPatchUpdate? UpdatePatch(IReadOnlyList<RawHistoryRow> all, Guid ownerId, Guid id, DateOnly effectiveDate, CompensationProfileInput profile)
    {
        var currentRow = all.FirstOrDefault(x => x.Id == id);
        if (currentRow is null) return null;

        var entries = BuildEntries(all, ownerId);
        var currentEntry = entries.First(x => x.Id == id);
        _ = GermanCompensationCalculator.Calculate(profile);
        var userEdits = BuildPatch(currentEntry.ResolvedProfile, profile);
        var others = all.Where(x => x.Id != id)
            .OrderBy(x => x.EffectiveDate).ThenBy(x => x.Sequence).ThenBy(x => x.CreatedAt)
            .ToArray();

        // The state the event sits on. With an unchanged date the event keeps its place, so only the rows before it
        // count (the first of two events on one day starts from nothing and gets a full patch); a changed date puts
        // it behind everything on that date, as the store does.
        IReadOnlyList<RawHistoryRow> chain = effectiveDate == currentRow.EffectiveDate
            ? others.Where(x => Precedes(x, currentRow)).ToArray()
            : others;

        HistoryPromotion? promotion = null;
        if (effectiveDate != currentRow.EffectiveDate && others.Length > 0
            && Precedes(currentRow, others[0]) && others[0].EffectiveDate <= effectiveDate)
        {
            // The first event moves behind the next one: the next one is the new baseline.
            var next = others[0];
            var fullPatch = BuildPatch(null, entries.First(x => x.Id == next.Id).ResolvedProfile);
            promotion = new HistoryPromotion(next.Id, fullPatch.ToJsonString(JsonOptions));
            chain = chain.Select(x => x.Id == next.Id ? x with { Patch = fullPatch } : x).ToArray();
        }

        var insertionState = ResolveAtDate(chain, effectiveDate);
        var patch = insertionState is null
            ? BuildPatch(null, profile)
            : promotion is not null
                ? BuildPatch(insertionState, profile)
                : MergePatchObjects(currentRow.Patch.AsObject(), userEdits);

        var validationNode = insertionState is null
            ? ApplyPatch(null, patch)
            : ApplyPatch(JsonSerializer.SerializeToNode(insertionState, JsonOptions), patch);
        _ = DeserializeProfile(validationNode);
        return new HistoryPatchUpdate(patch, promotion);
    }

    /// <summary>Deleting the first event makes the next one the baseline: it needs a full patch. Null when nothing has to be promoted.</summary>
    public static HistoryPromotion? PromotionOnDelete(IReadOnlyList<RawHistoryRow> all, Guid ownerId, Guid id)
    {
        var ordered = all.OrderBy(x => x.EffectiveDate).ThenBy(x => x.Sequence).ThenBy(x => x.CreatedAt).ToArray();
        var index = Array.FindIndex(ordered, x => x.Id == id);
        if (index != 0 || ordered.Length <= 1) return null;
        var next = BuildEntries(ordered, ownerId)[1];
        return new HistoryPromotion(next.Id, BuildPatch(null, next.ResolvedProfile).ToJsonString(JsonOptions));
    }

    /// <summary>
    /// The timeline of one or several chains (several = the household view: each person's own chain; yearly figures are summed,
    /// the value per working hour is the summed value over the summed hours, and the marginal figure is the average
    /// of the chains in force, because a rate per hour or per next 100 gross cannot be added up). <paramref name="today"/> is the end when <paramref name="to"/> is not given.
    /// </summary>
    public static ProfileTimeline BuildTimeline(
        IReadOnlyList<HistoryChain> chains, DateOnly? from, DateOnly? to, DateOnly today)
    {
        var end = to ?? today;
        chains = chains.Where(x => x.Rows.Count > 0).ToArray();
        if (chains.Count == 0)
            return new ProfileTimeline(from ?? end.AddYears(-1), end, [], [], null);

        var allRows = chains.SelectMany(x => x.Rows)
            .OrderBy(x => x.EffectiveDate).ThenBy(x => x.Sequence).ThenBy(x => x.CreatedAt)
            .ToArray();
        var earliest = allRows[0].EffectiveDate;
        if (earliest > end) earliest = end;

        var start = from ?? earliest;
        if (start > end) throw new ArgumentException("Timeline start cannot be after end.");

        var entries = chains
            .SelectMany(chain => BuildEntries(chain.Rows, chain.OwnerId))
            .Where(x => x.EffectiveDate >= start && x.EffectiveDate <= end)
            .OrderBy(x => x.EffectiveDate).ThenBy(x => x.Sequence)
            .ToArray();

        var dates = BuildTimelineDates(start, end, allRows);
        var rawPoints = new List<(DateOnly Date, TimelineTotals Totals, RawHistoryRow? Source)>();
        foreach (var date in dates)
        {
            var totals = TimelineTotals.Zero;
            var covered = false;
            foreach (var chain in chains)
            {
                var resolved = ResolveAtDate(chain.Rows, date);
                if (resolved is null) continue;
                totals = totals.Add(GermanCompensationCalculator.Calculate(WithEffectiveYear(resolved, date.Year)));
                covered = true;
            }
            if (!covered) continue;
            rawPoints.Add((date, totals, allRows.LastOrDefault(x => x.EffectiveDate <= date)));
        }

        if (rawPoints.Count == 0)
            return new ProfileTimeline(start, end, entries, [], null);

        var baseline = rawPoints[0];
        // The company car is a taxable benefit in kind and therefore part of the payroll gross. The baseline, the
        // inflation-maintenance line and the nominal/real percentages all sit on that same basis.
        var baselineGross = RoundMoney(baseline.Totals.Gross + baseline.Totals.CarTaxable);
        var points = rawPoints.Select(point =>
        {
            var maintenance = InflationIndex.AdjustForPurchasingPower(baselineGross, baseline.Date, point.Date);
            var gross = RoundMoney(point.Totals.Gross);
            var carTaxable = RoundMoney(point.Totals.CarTaxable);
            var grossWithCar = RoundMoney(gross + carTaxable);
            var nominal = PercentChange(baselineGross, grossWithCar);
            var inflation = PercentChange(baselineGross, maintenance);
            var real = maintenance <= 0m ? 0m : (grossWithCar / maintenance - 1m) * 100m;
            return new ProfileTimelinePoint(
                point.Date,
                gross,
                RoundMoney(point.Totals.Net),
                RoundMoney(point.Totals.FullWorth),
                RoundMoney(point.Totals.EmployerCost),
                RoundMoney(point.Totals.HourlyValue),
                RoundMoney(point.Totals.Marginal),
                RoundMoney(point.Totals.Taxes),
                RoundMoney(point.Totals.Social),
                RoundMoney(point.Totals.Benefits),
                RoundMoney(point.Totals.CarImpact),
                carTaxable,
                grossWithCar,
                maintenance,
                RoundPercent(nominal),
                RoundPercent(inflation),
                RoundPercent(real),
                point.Source?.Id,
                point.Source?.Title,
                !InflationIndex.IsKnown(baseline.Date) || !InflationIndex.IsKnown(point.Date));
        }).ToArray();

        var current = points[^1];
        var summary = new ProfileTimelineSummary(
            points[0].Date,
            current.Date,
            baselineGross,
            current.GrossIncludingCompanyCarAnnual,
            current.CompanyCarTaxableBenefitAnnual,
            current.EstimatedCashNetAnnual,
            current.FullWorthCompensationValueAnnual,
            current.PurchasingPowerMaintenanceGrossAnnual,
            current.NominalChangeFromBaselinePercent,
            current.InflationFromBaselinePercent,
            current.RealChangeFromBaselinePercent,
            InflationIndex.FirstKnownDate,
            InflationIndex.LastKnownDate,
            current.InflationOutsideIndex);

        return new ProfileTimeline(start, end, entries, points, summary);
    }

    // ---- the ported helpers (FullWorth CompensationHistoryStore :354-660) ---------------------------------------

    public static IReadOnlyList<ProfileHistoryEntry> BuildEntries(IReadOnlyList<RawHistoryRow> rows, Guid ownerId)
    {
        var result = new List<ProfileHistoryEntry>();
        JsonNode? state = null;
        CompensationCalculationResult? previous = null;
        foreach (var row in rows.OrderBy(x => x.EffectiveDate).ThenBy(x => x.Sequence).ThenBy(x => x.CreatedAt))
        {
            state = ApplyPatch(state, row.Patch);
            var profile = DeserializeProfile(state);
            var calculation = GermanCompensationCalculator.Calculate(WithEffectiveYear(profile, row.EffectiveDate.Year));
            var delta = previous is null ? null : HistoryDelta(previous, calculation);
            result.Add(new ProfileHistoryEntry(
                row.Id, ownerId, row.EffectiveDate, row.Sequence,
                row.EventType, row.Title, row.Note, ChangedFields(row.Patch),
                profile, calculation, delta, row.CreatedAt, row.UpdatedAt));
            previous = calculation;
        }
        return result;
    }

    public static CompensationProfileInput? ResolveAtDate(IReadOnlyList<RawHistoryRow> rows, DateOnly date)
    {
        JsonNode? state = null;
        foreach (var row in rows
            .Where(x => x.EffectiveDate <= date)
            .OrderBy(x => x.EffectiveDate).ThenBy(x => x.Sequence).ThenBy(x => x.CreatedAt))
            state = ApplyPatch(state, row.Patch);
        return state is null ? null : DeserializeProfile(state);
    }

    private static bool Precedes(RawHistoryRow a, RawHistoryRow b) =>
        (a.EffectiveDate, a.Sequence, a.CreatedAt).CompareTo((b.EffectiveDate, b.Sequence, b.CreatedAt)) < 0;

    public static CompensationProfileInput? ResolveAtInsertion(IReadOnlyList<RawHistoryRow> rows, DateOnly date) => ResolveAtDate(rows, date);

    // Historical snapshots are calculated for the year they take effect, so age-dependent rules (e.g. the
    // childless care-insurance surcharge) use the age at the time. An explicit TaxYear on the profile wins.
    public static CompensationProfileInput WithEffectiveYear(CompensationProfileInput profile, int year) =>
        profile.TaxYear is null ? profile with { TaxYear = year } : profile;

    public static JsonObject MergePatchObjects(JsonObject original, JsonObject edits)
    {
        var result = original.DeepClone().AsObject();
        foreach (var item in edits)
        {
            if (item.Value is JsonObject editObject && result[item.Key] is JsonObject originalObject)
                result[item.Key] = MergePatchObjects(originalObject, editObject);
            else
                result[item.Key] = item.Value?.DeepClone();
        }
        return result;
    }

    public static JsonObject BuildPatch(CompensationProfileInput? before, CompensationProfileInput after)
    {
        _ = GermanCompensationCalculator.Calculate(after);
        var afterNode = JsonSerializer.SerializeToNode(after, JsonOptions)
            ?? throw new InvalidOperationException("Could not serialize compensation profile.");
        if (before is null)
            return afterNode.AsObject().DeepClone().AsObject();

        var beforeNode = JsonSerializer.SerializeToNode(before, JsonOptions)
            ?? throw new InvalidOperationException("Could not serialize compensation profile.");
        return Diff(beforeNode, afterNode) as JsonObject ?? new JsonObject();
    }

    public static JsonNode? Diff(JsonNode? before, JsonNode? after)
    {
        if (JsonNode.DeepEquals(before, after)) return new JsonObject();
        if (before is JsonObject beforeObject && after is JsonObject afterObject)
        {
            var patch = new JsonObject();
            foreach (var key in beforeObject.Select(x => x.Key).Union(afterObject.Select(x => x.Key)))
            {
                beforeObject.TryGetPropertyValue(key, out var oldValue);
                afterObject.TryGetPropertyValue(key, out var newValue);
                if (JsonNode.DeepEquals(oldValue, newValue)) continue;
                if (oldValue is JsonObject && newValue is JsonObject)
                {
                    var nested = Diff(oldValue, newValue);
                    if (nested is JsonObject nestedObject && nestedObject.Count > 0)
                        patch[key] = nestedObject;
                }
                else
                {
                    patch[key] = newValue?.DeepClone();
                }
            }
            return patch;
        }
        return after?.DeepClone();
    }

    public static JsonNode? ApplyPatch(JsonNode? target, JsonNode patch)
    {
        if (target is null)
            target = new JsonObject();

        if (patch is not JsonObject patchObject)
            return patch.DeepClone();

        var result = target is JsonObject existing
            ? existing.DeepClone().AsObject()
            : new JsonObject();

        foreach (var item in patchObject)
        {
            if (item.Value is null)
            {
                result.Remove(item.Key);
                continue;
            }

            if (item.Value is JsonObject childPatch
                && result[item.Key] is JsonObject childTarget)
                result[item.Key] = ApplyPatch(childTarget, childPatch);
            else
                result[item.Key] = item.Value.DeepClone();
        }

        return result;
    }

    public static CompensationProfileInput DeserializeProfile(JsonNode? node)
    {
        var profile = node?.Deserialize<CompensationProfileInput>(JsonOptions)
            ?? throw new InvalidOperationException("Compensation history contains an invalid profile.");
        _ = GermanCompensationCalculator.Calculate(profile);
        return profile;
    }

    public static IReadOnlyList<string> ChangedFields(JsonNode patch)
    {
        var fields = new List<string>();
        Flatten(patch, "", fields);
        return fields;
    }

    public static void Flatten(JsonNode? node, string prefix, List<string> fields)
    {
        if (node is not JsonObject obj)
        {
            if (!string.IsNullOrWhiteSpace(prefix)) fields.Add(prefix);
            return;
        }

        foreach (var item in obj)
        {
            var path = string.IsNullOrEmpty(prefix) ? item.Key : $"{prefix}.{item.Key}";
            if (item.Value is JsonObject nested && nested.Count > 0)
                Flatten(nested, path, fields);
            else
                fields.Add(path);
        }
    }

    public static IReadOnlyList<DateOnly> BuildTimelineDates(DateOnly start, DateOnly end, IReadOnlyList<RawHistoryRow> rows)
    {
        var dates = new SortedSet<DateOnly> { start, end };
        foreach (var row in rows.Where(x => x.EffectiveDate >= start && x.EffectiveDate <= end))
            dates.Add(row.EffectiveDate);

        var cursor = new DateOnly(start.Year, start.Month, 1);
        if (cursor < start) cursor = cursor.AddMonths(1);
        while (cursor <= end)
        {
            dates.Add(cursor);
            cursor = cursor.AddMonths(1);
        }
        return dates.ToArray();
    }

    public static ProfileHistoryDelta HistoryDelta(CompensationCalculationResult before, CompensationCalculationResult after) => new(
        RoundMoney(after.ContractualGrossAnnual - before.ContractualGrossAnnual),
        RoundMoney(after.EstimatedCashNetAnnual - before.EstimatedCashNetAnnual),
        RoundMoney(after.EmployerTotalCostAnnual - before.EmployerTotalCostAnnual),
        RoundMoney(after.FullWorthCompensationValueAnnual - before.FullWorthCompensationValueAnnual),
        RoundMoney(after.EffectiveNetValuePerWorkingHour - before.EffectiveNetValuePerWorkingHour),
        RoundMoney(TotalTaxes(after) - TotalTaxes(before)),
        RoundMoney(after.SocialInsurance.TotalAnnual - before.SocialInsurance.TotalAnnual));

    private static decimal TotalTaxes(CompensationCalculationResult result) =>
        result.Taxes.EstimatedIncomeTaxAnnual
        + result.Taxes.EstimatedSolidaritySurchargeAnnual
        + result.Taxes.EstimatedChurchTaxAnnual;

    private static decimal RoundMoney(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private static decimal PercentChange(decimal from, decimal to) => from <= 0m ? 0m : (to / from - 1m) * 100m;

    private static decimal RoundPercent(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Figures over the chains being shown (one person, or the household): yearly figures are summed; the value per
    /// working hour is the summed full-worth value over the summed working hours, and the marginal net of the next
    /// 100 gross is the average over the chains, because neither rate can be added up.
    /// </summary>
    private readonly record struct TimelineTotals(
        decimal Gross,
        decimal Net,
        decimal FullWorth,
        decimal EmployerCost,
        decimal WorkingHours,
        decimal MarginalSum,
        int Chains,
        decimal Taxes,
        decimal Social,
        decimal Benefits,
        decimal CarImpact,
        decimal CarTaxable)
    {
        public static TimelineTotals Zero => default;

        public decimal HourlyValue => WorkingHours <= 0m ? 0m : FullWorth / WorkingHours;

        public decimal Marginal => Chains == 0 ? 0m : MarginalSum / Chains;

        public TimelineTotals Add(CompensationCalculationResult c) => new(
            Gross + c.ContractualGrossAnnual,
            Net + c.EstimatedCashNetAnnual,
            FullWorth + c.FullWorthCompensationValueAnnual,
            EmployerCost + c.EmployerTotalCostAnnual,
            // The calculator gives the value per hour, not the hours: hours = value / value per hour.
            WorkingHours + (c.EffectiveNetValuePerWorkingHour > 0m ? c.FullWorthCompensationValueAnnual / c.EffectiveNetValuePerWorkingHour : 0m),
            MarginalSum + c.MarginalNetFromNext100Gross,
            Chains + 1,
            Taxes + TotalTaxes(c),
            Social + c.SocialInsurance.TotalAnnual,
            Benefits + c.PersonalBenefitsValueAnnual,
            CarImpact + c.CompanyCar.EstimatedNetCashImpactAnnual,
            CarTaxable + c.CompanyCar.TaxableBenefitAnnual);
    }
}
