using System.Text.Json;
using System.Text.Json.Nodes;
using Base.Core;
using Base.Service;
using Gehalt.Engine;
using Npgsql;

namespace Gehalt.Salary;

/// <summary>
/// What the salary services share: the statements that load a person's rows (every one names the owner, DATA-03), the person's day, the engine check that turns an
/// <see cref="ArgumentException"/> into an <see cref="Error"/>, and the view of a history entry. It runs no transaction itself: a service passes its read scope or its transaction.
/// </summary>
internal static class SalaryRows
{
    public const string HistorySql = "select id, effective_date, sort_order, event_type, title, note, patch::text, created_at, updated_at from history_events where user_id = $1 order by effective_date, sort_order, created_at, id";

    public const string ProfileSql = "select payload::text, pay_day, updated_at from profiles where user_id = $1";

    public const string OtherIncomeSql = "select id, income_type, label, monthly_amount, valid_from, valid_to, counts_toward_personal_income, note, created_at, updated_at from other_income where user_id = $1 order by valid_from desc, id";

    /// <summary>The row that becomes the baseline gets its full patch.</summary>
    public const string PromoteSql = "update history_events set patch = $3::jsonb, updated_at = $4 where id = $1 and user_id = $2";

    public static RawHistoryRow ReadHistory(NpgsqlDataReader r) => new(
        r.GetGuid(0), r.GetFieldValue<DateOnly>(1), r.GetInt32(2), r.GetString(3), r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5),
        JsonNode.Parse(r.GetString(6))!, r.GetFieldValue<DateTimeOffset>(7), r.GetFieldValue<DateTimeOffset>(8));

    public static (CompensationProfileInput Profile, int? PayDay, DateTimeOffset UpdatedAt) ReadProfile(NpgsqlDataReader r) =>
        (ProfileHistory.DeserializeProfile(JsonNode.Parse(r.GetString(0))), r.IsDBNull(1) ? null : r.GetInt16(1), r.GetFieldValue<DateTimeOffset>(2));

    public static OtherIncomeRow ReadOtherIncome(NpgsqlDataReader r) => new(
        r.GetGuid(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.GetDecimal(3), r.GetDecimal(3) * 12m, r.GetFieldValue<DateOnly>(4),
        r.IsDBNull(5) ? null : r.GetFieldValue<DateOnly>(5), r.GetBoolean(6), r.IsDBNull(7) ? null : r.GetString(7), r.GetFieldValue<DateTimeOffset>(8), r.GetFieldValue<DateTimeOffset>(9));

    /// <summary>The person's date now: the clock (CODE-05) in the zone the base knows for them.</summary>
    public static DateOnly Today(Caller caller, Zones zones, TimeProvider time) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), zones.For(caller)).DateTime);

    public static string Json(CompensationProfileInput profile) => JsonSerializer.Serialize(profile, ProfileHistory.JsonOptions);

    /// <summary>The profile as the engine takes it for a date: the services always set the year, so the engine never needs a clock.</summary>
    public static CompensationProfileInput ForYear(CompensationProfileInput profile, int year) => profile with { TaxYear = year };

    /// <summary>Runs the engine once. An invalid profile is an <see cref="Error"/> with the given code and the wrong field (camel case), never an exception.</summary>
    public static Error? CheckProfile(CompensationProfileInput profile, int year, string code) => Guard(() => _ = GermanCompensationCalculator.Calculate(ProfileHistory.WithEffectiveYear(profile, year)), code);

    /// <summary>The whole chain as it would be after a write must still read: an edit may leave a later event invalid. The statement runs only when this is null.</summary>
    public static Error? CheckChain(IEnumerable<RawHistoryRow> after) => Guard(() => _ = ProfileHistory.BuildEntries(after.ToArray(), Guid.Empty), "history.profile_invalid");

    /// <summary>The place of an event behind every other one of its date.</summary>
    public static int NextSequence(IEnumerable<RawHistoryRow> others, DateOnly date) => others.Where(r => r.EffectiveDate == date).Select(r => r.Sequence).DefaultIfEmpty(0).Max() + 1;

    /// <summary>The chain with the promoted row holding its full patch.</summary>
    public static IEnumerable<RawHistoryRow> Promoted(IEnumerable<RawHistoryRow> rows, HistoryPromotion? promotion) =>
        rows.Select(r => r.Id == promotion?.Id ? r with { Patch = JsonNode.Parse(promotion.PatchJson)! } : r);

    /// <summary>Runs an engine step; an <see cref="ArgumentException"/> (also out of range) or bad JSON becomes an <see cref="Error"/> with the code.</summary>
    public static Error? Guard(Action step, string code)
    {
        try { step(); return null; }
        catch (ArgumentException e) { return Invalid(code, e.ParamName, e.Message); }
        catch (JsonException e) { return Invalid(code, null, e.Message); }
    }

    private static Error Invalid(string code, string? param, string message)
    {
        var field = string.IsNullOrEmpty(param) ? "profile" : char.ToLowerInvariant(param[0]) + param[1..];
        var first = message.Split('\n')[0];
        return new Error(ErrorKind.Invalid, code, first, new Dictionary<string, string> { [field] = Validator.NotValid });
    }

    /// <summary>The profile in force on a date: the history chain; a person who has no history at all (only a saved profile) is held to the saved profile.</summary>
    public static CompensationProfileInput? InForce(IReadOnlyList<RawHistoryRow> rows, CompensationProfileInput? saved, DateOnly date) =>
        rows.Count == 0 ? saved : ProfileHistory.ResolveAtDate(rows, date);

    public static HistoryEntryView View(ProfileHistoryEntry e) => new(
        e.Id, e.EffectiveDate, e.Sequence, e.EventType, e.Title, e.Note, e.ChangedFields, e.ResolvedProfile,
        e.Calculation.ContractualGrossAnnual, e.Calculation.EstimatedCashNetAnnual, e.Calculation.EstimatedCashNetMonthly, e.Calculation.RulesTaxYear,
        e.DeltaFromPrevious, e.CreatedAt, e.UpdatedAt);
}
