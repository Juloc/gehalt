using System.Text.Json;
using Base.Core;
using Gehalt.Documents;
using Gehalt.Engine;
using Npgsql;

namespace Gehalt.Contracts;

/// <summary>A confirmed state of the contract (the values that hold from <c>ValidFrom</c> on).</summary>
public sealed record ContractStateRow(
    Guid Id, DateOnly ValidFrom, string Kind, decimal GrossMonthly, string? Employer, decimal? WeeklyHours, decimal? VacationDays, bool CompanyCar, decimal? BavEmployerShare, string? NoticePeriod,
    string? Position, IReadOnlyList<ContractField> Extras, string? Note, Guid? DocumentId, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <summary>A state to store. Two states of the same kind do not hold from the same day (<c>contract_state.exists</c>, the id of the existing one in <c>fields.existing</c>). It checks itself (FORM-02).</summary>
public sealed record ContractStateInput(
    DateOnly ValidFrom, string Kind, decimal GrossMonthly, string? Employer = null, decimal? WeeklyHours = null, decimal? VacationDays = null, bool CompanyCar = false, decimal? BavEmployerShare = null,
    string? NoticePeriod = null, string? Position = null, IReadOnlyList<ContractField>? Extras = null, string? Note = null)
{
    public static readonly IReadOnlyList<string> Kinds = [ContractKinds.Contract, ContractKinds.Addendum];

    public const decimal MaxMoney = 1_000_000m;

    /// <summary>The input cleaned (text trimmed, amounts rounded, empty text null) and every wrong field.</summary>
    public (ContractStateInput Clean, Validator Check) Normalize()
    {
        var v = new Validator();
        if (ValidFrom.Year is < 1950 or > 2200) v.Fail("validFrom", Validator.OutOfRange);
        var kind = v.OneOf("kind", string.IsNullOrWhiteSpace(Kind) ? ContractKinds.Contract : Kind.Trim().ToLowerInvariant(), Kinds);
        if (GrossMonthly is < 0m or > MaxMoney) v.Fail("grossMonthly", Validator.OutOfRange);
        if (WeeklyHours is < 0m or > 168m) v.Fail("weeklyHours", Validator.OutOfRange);
        if (VacationDays is < 0m or > 366m) v.Fail("vacationDays", Validator.OutOfRange);
        if (BavEmployerShare is < 0m or > MaxMoney) v.Fail("bavEmployerShare", Validator.OutOfRange);
        string? Opt(string field, string? text, int max) { var t = v.OptionalText(field, text, max); return string.IsNullOrWhiteSpace(t) ? null : t; }
        var extras = new List<ContractField>();
        foreach (var e in Extras ?? [])
        {
            var label = (e?.Label ?? "").Trim();
            var value = (e?.Value ?? "").Trim();
            if (label.Length is < 1 or > 60 || label.Contains(':') || value.Length is < 1 or > 200 || label.Any(char.IsControl) || value.Any(char.IsControl)) { v.Fail("extras", Validator.NotValid); continue; }
            extras.Add(new ContractField(label, value));
        }
        if (extras.Count > 20 || extras.Select(x => x.Label).Distinct(StringComparer.OrdinalIgnoreCase).Count() != extras.Count) v.Fail("extras", Validator.NotValid);
        var clean = this with
        {
            Kind = kind, GrossMonthly = Math.Round(GrossMonthly, 2, MidpointRounding.AwayFromZero), WeeklyHours = WeeklyHours is { } h ? Math.Round(h, 2) : null, VacationDays = VacationDays is { } d ? Math.Round(d, 2) : null,
            BavEmployerShare = BavEmployerShare is { } b ? Math.Round(b, 2, MidpointRounding.AwayFromZero) : null,
            Employer = Opt("employer", Employer, 160), NoticePeriod = Opt("noticePeriod", NoticePeriod, 160), Position = Opt("position", Position, 160), Note = Opt("note", Note, 1000), Extras = extras,
        };
        return (clean, v);
    }

    /// <summary>The input a contract draft makes: valid-from and gross must be there (the kind is <c>contract</c> when missing); what is missing is reported by field.</summary>
    public static (ContractStateInput? Input, Validator Check) FromDraft(ContractDraft? d)
    {
        var v = new Validator();
        if (d?.ValidFrom is null) v.Fail("validFrom", Validator.Required);
        if (d?.GrossMonthly is null) v.Fail("grossMonthly", Validator.Required);
        if (!v.Ok) return (null, v);
        return (new ContractStateInput(d!.ValidFrom!.Value, d.Kind ?? ContractKinds.Contract, d.GrossMonthly!.Value, d.Employer, d.WeeklyHours, d.VacationDays, d.CompanyCar ?? false, d.BavEmployerShare, d.NoticePeriod, d.Position, d.Extras, d.Note), v);
    }
}

/// <summary>The change of one state; <c>Id</c> comes from the address.</summary>
public sealed record ContractStateChange(
    Guid Id, DateOnly ValidFrom, string Kind, decimal GrossMonthly, string? Employer = null, decimal? WeeklyHours = null, decimal? VacationDays = null, bool CompanyCar = false, decimal? BavEmployerShare = null,
    string? NoticePeriod = null, string? Position = null, IReadOnlyList<ContractField>? Extras = null, string? Note = null)
{
    public ContractStateInput AsInput() => new(ValidFrom, Kind, GrossMonthly, Employer, WeeklyHours, VacationDays, CompanyCar, BavEmployerShare, NoticePeriod, Position, Extras, Note);
}

public sealed record ContractStateRef(Guid Id);

/// <summary>The contract part as one answer: the states, the change log (newest first, computed) and the hints from the check against the payslips (computed).</summary>
public sealed record ContractsView(IReadOnlyList<ContractStateRow> States, IReadOnlyList<ContractEvent> Events, IReadOnlyList<ContractHint> Hints);

internal static class ContractRows
{
    public const string Columns = "id, valid_from, kind, gross_monthly, employer, weekly_hours, vacation_days, company_car, bav_employer_share, notice_period, position, extras::text, note, document_id, created_at, updated_at";

    public const string AllSql = "select " + Columns + " from contract_states where user_id = $1 order by valid_from, created_at, id";

    public const string OneSql = "select " + Columns + " from contract_states where id = $1 and user_id = $2";

    public static ContractStateRow Read(NpgsqlDataReader r) => new(
        r.GetGuid(0), r.GetFieldValue<DateOnly>(1), r.GetString(2), r.GetDecimal(3), r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetDecimal(5), r.IsDBNull(6) ? null : r.GetDecimal(6),
        r.GetBoolean(7), r.IsDBNull(8) ? null : r.GetDecimal(8), r.IsDBNull(9) ? null : r.GetString(9), r.IsDBNull(10) ? null : r.GetString(10),
        JsonSerializer.Deserialize<List<ContractField>>(r.GetString(11), DocumentJson.Options) ?? [], r.IsDBNull(12) ? null : r.GetString(12), r.IsDBNull(13) ? null : r.GetGuid(13),
        r.GetFieldValue<DateTimeOffset>(14), r.GetFieldValue<DateTimeOffset>(15));

    public static ContractStateWrite Write(ContractStateRow s) => new(s.ValidFrom, s.Kind, s.GrossMonthly, s.Employer, s.WeeklyHours, s.VacationDays, s.CompanyCar, s.BavEmployerShare, s.NoticePeriod, s.Position, s.Extras, s.Note);

    public static ContractStateView View(ContractStateRow s) => new(s.Id, Write(s), s.CreatedAt, s.DocumentId);

    public static string ExtrasJson(ContractStateInput i) => JsonSerializer.Serialize(i.Extras ?? [], DocumentJson.Options);
}
