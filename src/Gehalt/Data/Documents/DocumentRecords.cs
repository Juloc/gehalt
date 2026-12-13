using System.Text.Json;
using System.Text.Json.Nodes;
using Base.Core;
using Gehalt.Engine;
using Npgsql;

namespace Gehalt.Documents;

public static class DocumentKind
{
    public const string Payslip = "payslip", Contract = "contract";

    /// <summary>The kinds this slice reads and commits; the table also knows <c>pension_statement</c> and <c>other</c> for milestone 3.</summary>
    public static readonly IReadOnlyList<string> Known = [Payslip, Contract];
}

public static class DocumentStatus
{
    public const string Pending = "pending", Reading = "reading", NeedsReview = "needs_review", Committed = "committed", Dismissed = "dismissed", Failed = "failed";

    public static readonly IReadOnlyList<string> All = [Pending, Reading, NeedsReview, Committed, Dismissed, Failed];
}

/// <summary>A file of the base's file part as a thing to read: the file is the person's own (the service looks at its owner), <c>Kind</c> says what to expect in it.</summary>
public sealed record NewDocument(Guid FileId, string Kind)
{
    public Validator Check()
    {
        var v = new Validator();
        if (FileId == Guid.Empty) v.Fail("fileId", Validator.Required);
        v.OneOf("kind", Kind, DocumentKind.Known);
        return v;
    }
}

/// <summary>Which documents to list (both optional). The newest 200 come back.</summary>
public sealed record DocumentQuery(string? Status = null, string? Kind = null)
{
    public Validator Check()
    {
        var v = new Validator();
        if (Status is not null) v.OneOf("status", Status, DocumentStatus.All);
        if (Kind is not null) v.OneOf("kind", Kind, DocumentKind.Known);
        return v;
    }
}

public sealed record DocumentRef(Guid Id);

/// <summary>Commits a document into its record; <c>Replace</c> says that a payslip of the month (or a contract state of the date and kind) that exists is replaced in place; without it that is a conflict.</summary>
public sealed record CommitInput(Guid Id, bool Replace = false);

/// <summary>A document as a list shows it: the row without the draft.</summary>
public sealed record DocumentRow(Guid Id, Guid FileId, string Kind, string Source, string Status, string? ErrorCode, string? Reader, decimal? Confidence, int Attempts, DateTimeOffset CreatedAt, DateTimeOffset? CommittedAt);

/// <summary>One document with its draft (null while nothing has read it); the file id is in the row.</summary>
public sealed record DocumentView(DocumentRow Row, DocumentDraft? Draft);

/// <summary>Where a value of the draft came from: <c>parser</c>, <c>ai</c> or <c>manual</c>, how sure that source was (0 to 1), and, when known, the label and the page.</summary>
public sealed record FieldSource(string Source, decimal Confidence, string? Label = null, int? Page = null);

/// <summary>The fields of a payslip draft; each may be missing. <c>Period</c> is any day of the month (the commit takes its month).</summary>
public sealed record PayslipDraft(
    DateOnly? Period = null, decimal? Gross = null, decimal? Net = null, decimal? Payout = null, decimal? WageTax = null, decimal? Solidarity = null, decimal? ChurchTax = null,
    decimal? PensionIns = null, decimal? UnemploymentIns = null, decimal? HealthIns = null, decimal? CareIns = null, decimal? CompanyCarBenefit = null,
    decimal? BavEmployee = null, decimal? BavEmployer = null, decimal? Bonus = null, string? Note = null);

/// <summary>The fields of a contract draft; each may be missing.</summary>
public sealed record ContractDraft(
    DateOnly? ValidFrom = null, string? Kind = null, string? Employer = null, decimal? GrossMonthly = null, decimal? WeeklyHours = null, decimal? VacationDays = null,
    bool? CompanyCar = null, decimal? BavEmployerShare = null, string? NoticePeriod = null, string? Position = null, IReadOnlyList<ContractField>? Extras = null, string? Note = null);

/// <summary>
/// What was read from a document, to be reviewed: the payslip or the contract fields (the one that fits <c>Kind</c>), where each field came from, and warnings as codes (<c>reading.*</c>, <c>ai.unavailable</c>).
/// <c>Fields</c> and <c>Warnings</c> are set by the server only; a review changes the values and the server marks the corrected ones.
/// </summary>
public sealed record DocumentDraft(string Kind, PayslipDraft? Payslip = null, ContractDraft? Contract = null, IReadOnlyDictionary<string, FieldSource>? Fields = null, IReadOnlyList<string>? Warnings = null);

/// <summary>The corrected values of a draft; the document is named by the address. The server decides which fields are now <c>manual</c>.</summary>
public sealed record ReviewInput(Guid Id, PayslipDraft? Payslip = null, ContractDraft? Contract = null);

/// <summary>How the draft goes into the database and back (a JSON column), and which of its fields a review changed.</summary>
public static class DocumentJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never };

    public static string Write(DocumentDraft draft) => JsonSerializer.Serialize(draft, Options);

    public static DocumentDraft? Read(string? json) => json is null ? null : JsonSerializer.Deserialize<DocumentDraft>(json, Options);

    /// <summary>The names of the fields whose value differs between two drafts of the same kind (a field that was empty and is filled counts), in camel case.</summary>
    public static IReadOnlyList<string> Changed(object? before, object? now)
    {
        var a = JsonSerializer.SerializeToNode(before, Options) as JsonObject ?? [];
        var b = JsonSerializer.SerializeToNode(now, Options) as JsonObject ?? [];
        return b.Select(p => p.Key).Where(k => !JsonNode.DeepEquals(a[k], b[k])).ToList();
    }
}

internal static class DocumentRows
{
    public const string Columns = "id, file_id, kind, source, status, error_code, reader, confidence, attempts, created_at, committed_at";

    public static DocumentRow Read(NpgsqlDataReader r) => new(
        r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetString(3), r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6),
        r.IsDBNull(7) ? null : r.GetDecimal(7), r.GetInt16(8), r.GetFieldValue<DateTimeOffset>(9), r.IsDBNull(10) ? null : r.GetFieldValue<DateTimeOffset>(10));

    public const string ListSql = "select " + Columns + " from documents where user_id = $1 and ($2::text is null or status = $2) and ($3::text is null or kind = $3) order by created_at desc, id limit 200";

    public const string ReadSql = "select " + Columns + ", draft::text from documents where id = $1 and user_id = $2";

    public static DocumentView ReadView(NpgsqlDataReader r) => new(Read(r), DocumentJson.Read(r.IsDBNull(11) ? null : r.GetString(11)));
}

/// <summary>What a review may store: a draft may be incomplete, but a value that is there must be sane (the commit checks the whole record again).</summary>
internal static class DraftChecks
{
    private const decimal Max = 1_000_000m;

    public static Validator Check(PayslipDraft d)
    {
        var v = new Validator();
        if (d.Period is { } p && p.Year is < 1990 or > 2200) v.Fail("period", Validator.OutOfRange);
        void Money(string field, decimal? x, bool negative) { if (x is { } n && (n > Max || n < (negative ? -Max : 0m))) v.Fail(field, Validator.OutOfRange); }
        Money("gross", d.Gross, false); Money("net", d.Net, false); Money("payout", d.Payout, false);
        Money("wageTax", d.WageTax, true); Money("solidarity", d.Solidarity, true); Money("churchTax", d.ChurchTax, true); Money("pensionIns", d.PensionIns, true);
        Money("unemploymentIns", d.UnemploymentIns, true); Money("healthIns", d.HealthIns, true); Money("careIns", d.CareIns, true); Money("companyCarBenefit", d.CompanyCarBenefit, true);
        Money("bavEmployee", d.BavEmployee, true); Money("bavEmployer", d.BavEmployer, true); Money("bonus", d.Bonus, true);
        v.OptionalText("note", d.Note, 1000, multiline: true);
        return v;
    }

    public static Validator Check(ContractDraft d)
    {
        var v = new Validator();
        if (d.ValidFrom is { } f && f.Year is < 1950 or > 2200) v.Fail("validFrom", Validator.OutOfRange);
        if (d.Kind is not null && !ContractStateKinds.Contains(d.Kind)) v.Fail("kind", Validator.NotValid);
        if (d.GrossMonthly is { } g && g is < 0m or > Max) v.Fail("grossMonthly", Validator.OutOfRange);
        if (d.WeeklyHours is { } h && h is < 0m or > 168m) v.Fail("weeklyHours", Validator.OutOfRange);
        if (d.VacationDays is { } days && days is < 0m or > 366m) v.Fail("vacationDays", Validator.OutOfRange);
        if (d.BavEmployerShare is { } b && b is < 0m or > Max) v.Fail("bavEmployerShare", Validator.OutOfRange);
        v.OptionalText("employer", d.Employer, 160); v.OptionalText("noticePeriod", d.NoticePeriod, 160); v.OptionalText("position", d.Position, 160); v.OptionalText("note", d.Note, 1000, multiline: true);
        if (d.Extras is { Count: > 20 }) v.Fail("extras", Validator.NotValid);
        return v;
    }

    private static readonly string[] ContractStateKinds = [ContractKinds.Contract, ContractKinds.Addendum];
}
