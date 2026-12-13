using System.Text.Json;
using System.Text.RegularExpressions;
using Base.Core;
using Gehalt.Integrations.Paperless;

namespace Gehalt.Paperless;

/// <summary>
/// What a person looks for in their Paperless: two patterns that are matched against the NAMES of the document types (Paperless itself filters names only by "contains" or "exact", so Gehalt reads the names and sends the ids), and an optional search text.
/// The defaults are those of ARCHITECTURE 5. A pattern is a regular expression, upper and lower case alike; it is never empty (an empty one would match every type).
/// </summary>
public sealed record PaperlessPatterns(string PayslipTypes, string ContractTypes, string? Text = null)
{
    public const string DefaultPayslipTypes = "(lohn|gehalt|entgelt|verdienst)s?abrechnung";
    public const string DefaultContractTypes = "arbeitsvertrag|anstellungsvertrag|vertragsnachtrag|vertragsänderung";
    public const int MaxPattern = 300, MaxText = 200;

    public static PaperlessPatterns Default { get; } = new(DefaultPayslipTypes, DefaultContractTypes);

    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static readonly TimeSpan MatchTime = TimeSpan.FromMilliseconds(100);

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    /// <summary>What is stored; a damaged value gives the defaults.</summary>
    public static PaperlessPatterns FromJson(string json)
    {
        try { return JsonSerializer.Deserialize<PaperlessPatterns>(json, JsonOptions) is { } p && p.Valid() ? p : Default; }
        catch (JsonException) { return Default; }
    }

    private bool Valid() => Compile(PayslipTypes) is not null && Compile(ContractTypes) is not null;

    /// <summary>The pattern as a regular expression with a time limit (a pattern of a person must not be able to stall the server); null when it is empty, too long or no pattern.</summary>
    public static Regex? Compile(string? pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern) || pattern.Length > MaxPattern) return null;
        try { return new Regex(pattern.Trim(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTime); }
        catch (ArgumentException) { return null; }
    }

    /// <summary>Checks the parts and names each wrong one (<c>query.payslipTypes</c>, <c>query.contractTypes</c>, <c>query.text</c>).</summary>
    public void Check(Validator v, string field = "query")
    {
        if (string.IsNullOrWhiteSpace(PayslipTypes)) v.Fail(field + ".payslipTypes", Validator.Required);
        else if (Compile(PayslipTypes) is null) v.Fail(field + ".payslipTypes", Validator.NotValid);
        if (string.IsNullOrWhiteSpace(ContractTypes)) v.Fail(field + ".contractTypes", Validator.Required);
        else if (Compile(ContractTypes) is null) v.Fail(field + ".contractTypes", Validator.NotValid);
        if (Text is { } t && (t.Length > MaxText || t.Any(char.IsControl))) v.Fail(field + ".text", Validator.NotValid);
    }

    /// <summary>The same patterns with the parts trimmed and an empty text as none.</summary>
    public PaperlessPatterns Clean() => new(PayslipTypes.Trim(), ContractTypes.Trim(), string.IsNullOrWhiteSpace(Text) ? null : Text.Trim());

    /// <summary>The ids of the document types whose name matches the pattern. A name that makes the match run out of time is no match.</summary>
    public static IReadOnlyList<long> Match(string pattern, IEnumerable<PaperlessName> names)
    {
        if (Compile(pattern) is not { } regex) return [];
        var ids = new List<long>();
        foreach (var n in names)
        {
            try { if (regex.IsMatch(n.Name)) ids.Add(n.Id); }
            catch (RegexMatchTimeoutException) { /* no match */ }
        }
        return ids;
    }
}

/// <summary>Save the connection of the person: the address, the token (none keeps the stored one) and what to look for.</summary>
public sealed record ConnectPaperlessInput(string Address, string? Token, PaperlessPatterns Query)
{
    public const int MaxToken = 500;

    public Validator Check()
    {
        var v = new Validator();
        if (string.IsNullOrWhiteSpace(Address)) v.Fail("address", Validator.Required);
        else if (PaperlessAddress.Normalize(Address) is null) v.Fail("address", Validator.NotValid);
        // a token is one word of letters and digits; anything with a space or a control character is a slip of the paste
        if (!string.IsNullOrWhiteSpace(Token) && (Token.Trim().Length > MaxToken || Token.Trim().Any(c => char.IsControl(c) || char.IsWhiteSpace(c)))) v.Fail("token", Validator.NotValid);
        if (Query is null) v.Fail("query", Validator.Required);
        else Query.Check(v);
        return v;
    }

    public string? CleanToken => string.IsNullOrWhiteSpace(Token) ? null : Token.Trim();
}

/// <summary>What the person sees of their connection: never the token, only whether there is one.</summary>
public sealed record PaperlessConnectionView(bool Connected, string Address, PaperlessPatterns Query, DateTimeOffset? LastRunAt, string? LastError, bool HasToken);

/// <summary>What a test learned.</summary>
public sealed record PaperlessTestAnswer(string? ServerVersion);

/// <summary>One find of the preview. <paramref name="Kind"/> is <c>payslip</c> or <c>contract</c> by the pattern that matched its type.</summary>
public sealed record PaperlessFind(long Id, string Title, DateOnly? Created, string Kind);

/// <summary>The first finds, nothing stored. <paramref name="MatchedTypes"/> is how many document types the two patterns matched (none: nothing is looked for, and no find is shown).</summary>
public sealed record PaperlessPreview(IReadOnlyList<PaperlessFind> Finds, int Total, int MatchedTypes);

/// <summary>Which names to list: <c>correspondents</c>, <c>document_types</c>, <c>tags</c> or <c>custom_fields</c>.</summary>
public sealed record PaperlessNamesInput(string Kind)
{
    public static PaperlessNameKind? KindOf(string? kind) => kind switch
    {
        "correspondents" => PaperlessNameKind.Correspondents,
        "document_types" => PaperlessNameKind.DocumentTypes,
        "tags" => PaperlessNameKind.Tags,
        "custom_fields" => PaperlessNameKind.CustomFields,
        _ => null,
    };
}
