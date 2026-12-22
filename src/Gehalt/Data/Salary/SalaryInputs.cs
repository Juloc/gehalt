using Base.Core;
using Gehalt.Engine;

namespace Gehalt.Salary;

/// <summary>The profile to store and the usual day of the salary payment (1 to 31, or null).</summary>
public sealed record SaveProfileInput(CompensationProfileInput Profile, int? PayDay = null)
{
    public Validator Check()
    {
        var v = new Validator();
        if (Profile is null) v.Fail("profile", Validator.Required);
        if (PayDay is { } day) v.Int("payDay", day, 1, 31);
        return v;
    }
}

/// <summary>What a history event needs; it checks itself (FORM-02). The profile is checked by the engine in the service.</summary>
public sealed record NewHistoryEvent(DateOnly EffectiveDate, string EventType, string Title, string? Note, CompensationProfileInput Profile)
{
    public static readonly IReadOnlyList<string> EventTypes = ["salary", "tax", "marriage", "child", "family", "worktime", "benefit", "company-car", "pension", "insurance", "job", "other", "combined"];

    public (string EventType, string Title, string? Note, Validator Check) Clean() => HistoryInput.Clean(EffectiveDate, EventType, Title, Note, Profile);
}

/// <summary>The change of one event; <c>Id</c> comes from the address.</summary>
public sealed record HistoryEventChange(Guid Id, DateOnly EffectiveDate, string EventType, string Title, string? Note, CompensationProfileInput Profile)
{
    public (string EventType, string Title, string? Note, Validator Check) Clean() => HistoryInput.Clean(EffectiveDate, EventType, Title, Note, Profile);
}

public sealed record HistoryEventRef(Guid Id);

internal static class HistoryInput
{
    public static (string EventType, string Title, string? Note, Validator Check) Clean(DateOnly date, string? type, string? title, string? note, CompensationProfileInput? profile)
    {
        var v = new Validator();
        if (date.Year is < 1900 or > 2200) v.Fail("effectiveDate", Validator.OutOfRange);
        var t = v.OneOf("eventType", string.IsNullOrWhiteSpace(type) ? "other" : type.Trim().ToLowerInvariant(), NewHistoryEvent.EventTypes);
        var ti = v.Text("title", title, 160);
        var n = v.OptionalText("note", note, 1000, multiline: true);
        if (profile is null) v.Fail("profile", Validator.Required);
        return (t, ti, string.IsNullOrWhiteSpace(n) ? null : n, v);
    }
}

public sealed record TimelineQuery(DateOnly? From = null, DateOnly? To = null)
{
    /// <summary>Both bounds lie within the years the rest of the slice accepts (else a timeline of centuries), and from is not after to.</summary>
    public Validator Check()
    {
        var v = new Validator();
        if (From is { Year: < 1900 or > 2200 }) v.Fail("from", Validator.OutOfRange);
        if (To is { Year: < 1900 or > 2200 }) v.Fail("to", Validator.OutOfRange);
        if (From is { } f && To is { } t && f > t) v.Fail("from", Validator.OutOfRange);
        return v;
    }
}

public sealed record MonthsQuery(int Year = 0)
{
    public Validator Check()
    {
        var v = new Validator();
        v.Int("year", Year, 1900, 2200);
        return v;
    }
}

/// <summary>A regular income that is no salary (a pension received, alimony). The kind is an open set, folded to a slug.</summary>
public sealed record NewOtherIncome(string IncomeType, string? Label, decimal MonthlyAmount, DateOnly ValidFrom, DateOnly? ValidTo = null, bool CountsTowardPersonalIncome = false, string? Note = null)
{
    public (string IncomeType, string? Label, decimal Amount, string? Note, Validator Check) Clean() => OtherIncomeInput.Clean(IncomeType, Label, MonthlyAmount, ValidFrom, ValidTo, Note);
}

public sealed record OtherIncomeChange(Guid Id, string IncomeType, string? Label, decimal MonthlyAmount, DateOnly ValidFrom, DateOnly? ValidTo = null, bool CountsTowardPersonalIncome = false, string? Note = null)
{
    public (string IncomeType, string? Label, decimal Amount, string? Note, Validator Check) Clean() => OtherIncomeInput.Clean(IncomeType, Label, MonthlyAmount, ValidFrom, ValidTo, Note);
}

public sealed record OtherIncomeRef(Guid Id);

internal static class OtherIncomeInput
{
    public const decimal MaxMonthly = 1_000_000m;

    /// <summary>The suggestions for the kind (the stored kind is free); the text of each is <c>salary.income_type.&lt;slug&gt;</c>.</summary>
    public static readonly string[] Suggested = ["halbwaisenrente", "waisenrente", "witwenrente", "erwerbsminderungsrente", "unfallrente", "betriebsrente", "private-rente", "unterhalt", "kindergeld", "elterngeld", "bafoeg", "stipendium", "mieteinnahmen", "nebentaetigkeit", "sonstiges"];

    /// <summary>"Private Rente" becomes "private-rente": the same kind groups together however it was typed.</summary>
    public static string Slug(string? type)
    {
        if (string.IsNullOrWhiteSpace(type)) return "";
        var b = new System.Text.StringBuilder();
        foreach (var ch in type.Trim().ToLowerInvariant())
            if (char.IsLetterOrDigit(ch)) b.Append(ch);
            else if (ch is ' ' or '-' or '_' or '/' or '.' or '\t') b.Append('-');
        var slug = b.ToString().Trim('-');
        while (slug.Contains("--", StringComparison.Ordinal)) slug = slug.Replace("--", "-", StringComparison.Ordinal);
        return slug.Length > 60 ? slug[..60].Trim('-') : slug;
    }

    /// <summary>The kind for the history line: the person's own words (which may hold an amount) are never written there.</summary>
    public static string AuditKind(string slug) => Suggested.Contains(slug) ? slug : "custom";

    public static (string IncomeType, string? Label, decimal Amount, string? Note, Validator Check) Clean(string? type, string? label, decimal amount, DateOnly from, DateOnly? to, string? note)
    {
        var v = new Validator();
        var slug = Slug(type);
        if (slug.Length == 0) v.Fail("incomeType", Validator.Required);
        var l = v.OptionalText("label", label, 120);
        var n = v.OptionalText("note", note, 1000, multiline: true);
        if (amount is < 0m or > MaxMonthly) v.Fail("monthlyAmount", Validator.OutOfRange);
        if (from.Year is < 1900 or > 2200) v.Fail("validFrom", Validator.OutOfRange);
        if (to is { } end && (end.Year is < 1900 or > 2200 || end < from)) v.Fail("validTo", Validator.OutOfRange);
        return (slug, string.IsNullOrWhiteSpace(l) ? null : l, Math.Round(amount, 2, MidpointRounding.AwayFromZero), string.IsNullOrWhiteSpace(n) ? null : n, v);
    }
}
