// stopgap, hand over to base (C-14)
using Base.Core;

namespace Gehalt.Integrations.Paperless;

/// <summary>
/// The one source of documents of a Paperless, read only (never <c>post_document</c>). It speaks of documents, text and bytes, never of payslips or contracts, so the base can take it over and the app <c>paper</c> can replace it unchanged.
/// An expected failure is an <see cref="Error"/> whose code is one of <see cref="PaperlessCodes"/>: never a message with an address or a token.
/// </summary>
public interface IPaperlessSource
{
    /// <summary>One page of documents (page 1 is the first), always in the order of their id, so a cursor works. No filter is required.</summary>
    Task<Result<PaperlessListPage>> ListAsync(PaperlessTarget target, PaperlessQuery query, int page, CancellationToken ct);

    /// <summary>One document with the text Paperless itself read from it (<c>content</c>) and its custom-field values.</summary>
    Task<Result<PaperlessDocument>> GetAsync(PaperlessTarget target, long id, CancellationToken ct);

    /// <summary>The file: the original as it was added (<paramref name="original"/>), or the archive version Paperless made (<c>/download/</c>); two calls. At most 25 MiB, a pdf or a picture judged by its first bytes.</summary>
    Task<Result<PaperlessFile>> DownloadAsync(PaperlessTarget target, long id, bool original, CancellationToken ct);

    /// <summary>All names of one kind (correspondents, document types, tags, custom fields), for pickers and for matching a pattern against the names.</summary>
    Task<Result<IReadOnlyList<PaperlessName>>> NamesAsync(PaperlessTarget target, PaperlessNameKind kind, CancellationToken ct);

    /// <summary>Whether the address and the token work: one small request.</summary>
    Task<Result<PaperlessInfo>> TestAsync(PaperlessTarget target, CancellationToken ct);
}

/// <summary>The codes of the failures of the reader.</summary>
public static class PaperlessCodes
{
    public const string Unreachable = "paperless.unreachable", Refused = "paperless.refused", RateLimited = "paperless.rate_limited", TooLarge = "paperless.too_large",
        AddressNotAllowed = PaperlessAddress.Code, Failed = "paperless.failed", NotADocument = "paperless.not_a_document";
}

/// <summary>
/// What to list. Every part is optional. <paramref name="Text"/> is Paperless's own search; <paramref name="DocumentTypeIds"/> become <c>document_type__id__in</c>, <paramref name="TagIds"/> <c>tags__id__all</c>;
/// <paramref name="AfterId"/> is <c>id__gt</c> and <paramref name="ModifiedAfter"/> is <c>modified__gt</c> (a cursor of either kind); <paramref name="PageSize"/> is clamped to 1 to 100.
/// </summary>
public sealed record PaperlessQuery(string? Text = null, IReadOnlyList<long>? DocumentTypeIds = null, IReadOnlyList<long>? TagIds = null, long? AfterId = null, DateTimeOffset? ModifiedAfter = null, int PageSize = 25);

public sealed record PaperlessSummary(long Id, string Title, DateOnly? Created, DateTimeOffset? Modified, long? DocumentType, long? Correspondent, IReadOnlyList<long> Tags);

/// <summary>One page of finds: the page after it (null at the last one) and how many there are in all.</summary>
public sealed record PaperlessListPage(IReadOnlyList<PaperlessSummary> Items, int Count, int? NextPage);

public sealed record PaperlessFieldValue(long FieldId, string? Value);

public sealed record PaperlessDocument(PaperlessSummary Summary, string? Content, string? OriginalFileName, IReadOnlyList<PaperlessFieldValue> CustomFields);

/// <summary>The bytes of a file, its type from its first bytes (<c>application/pdf</c>, <c>image/jpeg</c>, <c>image/png</c>, <c>image/webp</c>) and a name for it.</summary>
public sealed record PaperlessFile(byte[] Bytes, string MediaType, string FileName);

public enum PaperlessNameKind { Correspondents, DocumentTypes, Tags, CustomFields }

public sealed record PaperlessName(long Id, string Name);

/// <summary>What a test learned: the version the server names, if it does.</summary>
public sealed record PaperlessInfo(string? ServerVersion);
