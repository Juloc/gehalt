using System.Security.Cryptography;
using Base.Accounts;
using Base.Web;
using Gehalt.Documents;
using Microsoft.Extensions.DependencyInjection;

namespace Gehalt.Tests;

/// <summary>What the document tests share: base file rows without bytes (the services look at the row only), a document that waits for its review, and the doors under a few prefixes.</summary>
internal static class DocumentKit
{
    /// <summary>A live base file of the person (a row of <c>files</c>); the content hash is the one given or a fresh one.</summary>
    public static async Task<Guid> FileAsync(SalaryApp app, Guid person, string media = "application/pdf", string ownerKey = "", byte[]? sha = null)
    {
        var id = Guid.NewGuid();
        await app.Kit.ScalarTextAsync("insert into files (id, user_id, owner_key, name, media_type, declared_type, size, sha256, created_at) values ($1, $2, $3, $4, $5, $6, $7, $8, $9) returning 1",
            id, person, ownerKey, "slip.pdf", media, media, 1234L, sha ?? SHA256.HashData(id.ToByteArray()), DateTimeOffset.UtcNow);
        return id;
    }

    public static StoredFile Stored(Guid id, Guid person, string ownerKey, string media = "application/pdf") =>
        new(id, person, ownerKey, "slip.pdf", media, media, 1234L, SHA256.HashData(id.ToByteArray()), DateTimeOffset.UtcNow);

    /// <summary>A document of the person in <c>needs_review</c> with the draft (what the reading of milestone 2c will produce), as the service made it from a file.</summary>
    public static async Task<Guid> ReviewableAsync(SalaryApp app, SalaryApp.Person person, DocumentDraft draft)
    {
        var id = (await person.OkAsync("POST", "/api/documents", new { fileId = await FileAsync(app, person.Id), kind = draft.Kind })).GetGuid();
        await app.Kit.ScalarTextAsync("update documents set status = 'needs_review', draft = $2::jsonb, reader = 'parser', confidence = 0.8 where id = $1 returning 1", id, DocumentJson.Write(draft));
        return id;
    }

    public static DocumentDraft SlipDraft(string period = "2026-08-31", decimal gross = 5000m, decimal net = 3112.34m) =>
        new(DocumentKind.Payslip, Payslip: new PayslipDraft(DateOnly.Parse(period), gross, net, net - 100m, WageTax: 735.10m, Bonus: 500m),
            Fields: new Dictionary<string, FieldSource> { ["gross"] = new("parser", 0.8m, "gesamtbrutto"), ["net"] = new("parser", 0.8m, "nettoverdienst") }, Warnings: ["reading.check_values"]);

    public static DocumentDraft ContractDraft(string validFrom = "2026-07-01", decimal gross = 5400m) =>
        new(DocumentKind.Contract, Contract: new ContractDraft(DateOnly.Parse(validFrom), "addendum", "Beispiel GmbH", gross, 40m, 30m, true, null, "3 Monate", null, [new("Probezeit", "6 Monate")]));

    /// <summary>The doors the app declares under the prefixes, as "METHOD path?query" like <see cref="SalaryApp.Doors"/>.</summary>
    public static IReadOnlyList<string> Doors(SalaryApp app, params string[] prefixes)
    {
        var options = app.Kit.App.Services.GetRequiredService<BaseAppOptions>();
        return ServiceEndpoints.Declared(app.Kit.App.Services, options.Doors)
            .Where(e => prefixes.Any(p => e.Path == p || e.Path.StartsWith(p + "/", StringComparison.Ordinal)))
            .Select(e =>
            {
                var input = InputOf(e.Service);
                var query = e.Method != "GET" ? [] : input.GetProperties().Select(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..]).Where(n => !e.Path.Contains("{" + n + "}", StringComparison.OrdinalIgnoreCase)).ToArray();
                return $"{e.Method} {e.Path}" + (query.Length == 0 ? "" : "?" + string.Join("&", query));
            }).Order().ToList();
    }

    private static Type InputOf(Type t)
    {
        for (var b = t.BaseType; b is not null; b = b.BaseType)
            if (b.IsGenericType && b.GetGenericTypeDefinition() == typeof(Base.Service.Service<,>)) return b.GenericTypeArguments[0];
        throw new InvalidOperationException(t.Name);
    }
}
