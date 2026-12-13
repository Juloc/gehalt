// stopgap, hand over to base (C-14)
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Base.Core;
using Base.Web.Files;

namespace Gehalt.Integrations.Paperless;

/// <summary>
/// Reads a Paperless over its REST API with a token, read only. Polite and bounded: at most <see cref="MaxAtOnce"/> requests at once to one address (the limit belongs to the Paperless, not to the caller), a wait and a new try on
/// 429, 502, 503 and 504 (the time the server names in <c>Retry-After</c>, else 2, 4 and 8 seconds, waited on the <see cref="TimeProvider"/>), no redirects, an answer of JSON of at most 16 MiB, a file of at most 25 MiB whose type is judged by its first bytes.
/// Every address is the stored address plus a fixed path: of a <c>next</c> link of the server only the page number is read, so a link to another host is never called. The connection itself checks where the name resolves (<see cref="PaperlessAddress"/>).
/// An expected failure is an <see cref="Error"/> with a code of <see cref="PaperlessCodes"/>; the token is never in a message, an exception or a log.
/// </summary>
public sealed class PaperlessClient : IPaperlessSource, IDisposable
{
    public const int MaxAtOnce = 2;
    public const int MaxJsonBytes = 16 * 1024 * 1024;
    public const int MaxDownloadBytes = 25 * 1024 * 1024;
    private const int MaxNames = 5000;

    /// <summary>The waits before the second, third and fourth try, when the server names none.</summary>
    private static readonly int[] BackoffSeconds = [2, 4, 8];

    private static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(1);

    // the limit belongs to the address, so it is shared by every client and every caller of this process; the key is the origin
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new();

    private readonly HttpClient _http;
    private readonly TimeProvider _time;

    /// <summary>The real client connects through the guard of <see cref="PaperlessAddress"/>; a test passes a handler of its own.</summary>
    public PaperlessClient(TimeProvider time, HttpMessageHandler? handler = null)
    {
        _time = time;
        _http = new HttpClient(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false, ConnectCallback = PaperlessAddress.GuardedConnectAsync, ConnectTimeout = TimeSpan.FromSeconds(5) })
        { Timeout = TimeSpan.FromSeconds(100) };
    }

    public void Dispose() => _http.Dispose();

    public async Task<Result<PaperlessListPage>> ListAsync(PaperlessTarget target, PaperlessQuery query, int page, CancellationToken ct)
    {
        var parts = new List<string>
        {
            "ordering=id",
            "page_size=" + Math.Clamp(query.PageSize, 1, 100).ToString(CultureInfo.InvariantCulture),
            "page=" + Math.Max(page, 1).ToString(CultureInfo.InvariantCulture),
            // the list without the text of every document: one page stays small, the text is asked for by GetAsync
            "fields=id,title,created,modified,document_type,correspondent,tags",
        };
        if (!string.IsNullOrWhiteSpace(query.Text)) parts.Add("query=" + Uri.EscapeDataString(query.Text.Trim()));
        if (query.DocumentTypeIds is { Count: > 0 } types) parts.Add("document_type__id__in=" + Join(types));
        if (query.TagIds is { Count: > 0 } tags) parts.Add("tags__id__all=" + Join(tags));
        if (query.AfterId is { } after) parts.Add("id__gt=" + after.ToString(CultureInfo.InvariantCulture));
        if (query.ModifiedAfter is { } modified) parts.Add("modified__gt=" + Uri.EscapeDataString(modified.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)));
        return await JsonAsync<PaperlessListPage>(target, "api/documents/?" + string.Join('&', parts), root =>
        {
            if (!root.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array) return Fail(PaperlessCodes.Failed);
            var items = new List<PaperlessSummary>();
            foreach (var e in results.EnumerateArray()) if (Summary(e) is { } s) items.Add(s);
            var count = root.TryGetProperty("count", out var c) && c.TryGetInt32(out var n) ? n : items.Count;
            return new PaperlessListPage(items, count, NextPage(root, page));
        }, ct);
    }

    public Task<Result<PaperlessDocument>> GetAsync(PaperlessTarget target, long id, CancellationToken ct) =>
        JsonAsync<PaperlessDocument>(target, $"api/documents/{id.ToString(CultureInfo.InvariantCulture)}/", root =>
        {
            if (Summary(root) is not { } summary) return Fail(PaperlessCodes.Failed);
            var fields = new List<PaperlessFieldValue>();
            if (root.TryGetProperty("custom_fields", out var custom) && custom.ValueKind == JsonValueKind.Array)
                foreach (var f in custom.EnumerateArray())
                    if (f.ValueKind == JsonValueKind.Object && f.TryGetProperty("field", out var field) && field.TryGetInt64(out var fieldId))
                        fields.Add(new(fieldId, f.TryGetProperty("value", out var v) ? ValueText(v) : null));
            return new PaperlessDocument(summary, Text(root, "content"), Text(root, "original_file_name"), fields);
        }, ct);

    public Task<Result<PaperlessFile>> DownloadAsync(PaperlessTarget target, long id, bool original, CancellationToken ct) =>
        SendAsync<PaperlessFile>(target, $"api/documents/{id.ToString(CultureInfo.InvariantCulture)}/download/" + (original ? "?original=true" : ""), json: false, async (response, token) =>
        {
            if (response.Content.Headers.ContentLength > MaxDownloadBytes) return Fail(PaperlessCodes.TooLarge);
            await using var stream = await response.Content.ReadAsStreamAsync(token);
            // the first bytes decide before the rest is read: an answer that is no document (a login page, an error page) is dropped at once
            var head = new byte[FileKinds.HeadBytes];
            var headLength = await FillAsync(stream, head, token);
            var type = FileKinds.Sniff(head.AsSpan(0, headLength));
            if (type is not ("application/pdf" or "image/jpeg" or "image/png" or "image/webp")) return Fail(PaperlessCodes.NotADocument);
            using var kept = new MemoryStream();
            kept.Write(head, 0, headLength);
            var buffer = new byte[80 * 1024];
            int n;
            while ((n = await stream.ReadAsync(buffer, token)) > 0)
            {
                if (kept.Length + n > MaxDownloadBytes) return Fail(PaperlessCodes.TooLarge);
                kept.Write(buffer, 0, n);
            }
            if (kept.Length > MaxDownloadBytes) return Fail(PaperlessCodes.TooLarge);
            return new PaperlessFile(kept.ToArray(), type, FileNameOf(response, id, type));
        }, ct);

    public async Task<Result<IReadOnlyList<PaperlessName>>> NamesAsync(PaperlessTarget target, PaperlessNameKind kind, CancellationToken ct)
    {
        var path = kind switch
        {
            PaperlessNameKind.Correspondents => "api/correspondents/",
            PaperlessNameKind.DocumentTypes => "api/document_types/",
            PaperlessNameKind.Tags => "api/tags/",
            PaperlessNameKind.CustomFields => "api/custom_fields/",
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        var all = new List<PaperlessName>();
        for (int page = 1, guard = 0; guard < 20 && all.Count < MaxNames; guard++)
        {
            var one = await JsonAsync<(List<PaperlessName> Names, int? Next)>(target, $"{path}?page_size=1000&page={page}", root =>
            {
                if (!root.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array) return Fail(PaperlessCodes.Failed);
                var names = new List<PaperlessName>();
                foreach (var e in results.EnumerateArray())
                    if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty("id", out var id) && id.TryGetInt64(out var idValue) && Text(e, "name") is { } name && name.Trim().Length > 0)
                        names.Add(new(idValue, name.Trim()));
                return (Names: names, Next: NextPage(root, page));
            }, ct);
            if (!one.Ok) return one.Error!;
            all.AddRange(one.Value.Names);
            if (one.Value.Next is not { } next || next <= page) break;
            page = next;
        }
        return all.GroupBy(n => n.Id).Select(g => g.First()).OrderBy(n => n.Name, StringComparer.CurrentCultureIgnoreCase).Take(MaxNames).ToList();
    }

    public Task<Result<PaperlessInfo>> TestAsync(PaperlessTarget target, CancellationToken ct) =>
        SendAsync<PaperlessInfo>(target, "api/documents/?page_size=1&fields=id", json: true, (response, _) =>
            Task.FromResult<Result<PaperlessInfo>>(new PaperlessInfo(response.Headers.TryGetValues("X-Version", out var v) ? v.FirstOrDefault() : null)), ct);

    // ---- one call: the gate, the retries, the bounds ----

    private Task<Result<T>> JsonAsync<T>(PaperlessTarget target, string relative, Func<JsonElement, Result<T>> map, CancellationToken ct) =>
        SendAsync<T>(target, relative, json: true, async (response, token) =>
        {
            var body = await BoundedBody.ReadAsync(response.Content, MaxJsonBytes, token);
            if (body is null) return Fail(PaperlessCodes.TooLarge);
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? map(doc.RootElement) : Fail(PaperlessCodes.Failed);
        }, ct);

    private async Task<Result<T>> SendAsync<T>(PaperlessTarget target, string relative, bool json, Func<HttpResponseMessage, CancellationToken, Task<Result<T>>> read, CancellationToken ct)
    {
        // the stored address plus a path of ours: nothing of an answer ever decides where the next call goes
        var uri = new Uri(target.Address, relative);
        var gate = Gates.GetOrAdd(target.Address.GetLeftPart(UriPartial.Authority).ToLowerInvariant(), _ => new SemaphoreSlim(MaxAtOnce));
        for (var attempt = 0; ; attempt++)
        {
            TimeSpan? wait = null;
            Result<T>? result = null;
            await gate.WaitAsync(ct);
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                request.Headers.Authorization = new AuthenticationHeaderValue("Token", target.Token.Trim());
                request.Headers.Accept.ParseAdd(json ? "application/json; version=10" : "*/*");
                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
                if (Retryable(response.StatusCode) && attempt < BackoffSeconds.Length) wait = Wait(response, attempt);
                else if (!response.IsSuccessStatusCode) result = Fail(CodeOf(response.StatusCode));
                else result = await read(response, ct);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { result = Fail(PaperlessCodes.Unreachable); }     // the time limit of the client
            catch (HttpRequestException e) { result = Fail(HasAddressFault(e) ? PaperlessCodes.AddressNotAllowed : PaperlessCodes.Unreachable); }
            catch (PaperlessAddressException) { result = Fail(PaperlessCodes.AddressNotAllowed); }
            catch (Exception e) when (e is JsonException or InvalidDataException or IOException) { result = Fail(PaperlessCodes.Failed); }
            finally { gate.Release(); }
            if (wait is null) return result!.Value;
            // the gate is free while we wait: another call may use it
            await Task.Delay(wait.Value, _time, ct);
        }
    }

    private static bool HasAddressFault(Exception e)
    {
        for (var x = e; x is not null; x = x.InnerException) if (x is PaperlessAddressException) return true;
        return false;
    }

    private static bool Retryable(HttpStatusCode status) => status is HttpStatusCode.TooManyRequests or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;

    private static string CodeOf(HttpStatusCode status) => status switch
    {
        HttpStatusCode.TooManyRequests => PaperlessCodes.RateLimited,
        HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout => PaperlessCodes.Unreachable,
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => PaperlessCodes.Refused,
        _ => PaperlessCodes.Failed,
    };

    /// <summary>What the server says in <c>Retry-After</c> (seconds or a date), else 2, 4, 8 seconds; never more than a minute.</summary>
    private TimeSpan Wait(HttpResponseMessage response, int attempt)
    {
        var after = response.Headers.RetryAfter;
        if (after?.Delta is { } delta && delta > TimeSpan.Zero) return Cap(delta);
        if (after?.Date is { } date && date - _time.GetUtcNow() is var until && until > TimeSpan.Zero) return Cap(until);
        return TimeSpan.FromSeconds(BackoffSeconds[attempt]);

        static TimeSpan Cap(TimeSpan v) => v > LongestWait ? LongestWait : v;
    }

    private static Error Fail(string code) => new(code switch
    {
        PaperlessCodes.RateLimited => ErrorKind.TooMany,
        PaperlessCodes.TooLarge => ErrorKind.TooLarge,
        PaperlessCodes.AddressNotAllowed => ErrorKind.Invalid,
        _ => ErrorKind.BadGateway,
    }, code, code switch
    {
        PaperlessCodes.Unreachable => "The Paperless could not be reached.",
        PaperlessCodes.Refused => "The Paperless refused the token.",
        PaperlessCodes.RateLimited => "The Paperless asks to slow down.",
        PaperlessCodes.TooLarge => "The answer of the Paperless is too large.",
        PaperlessCodes.AddressNotAllowed => "This address is not allowed.",
        PaperlessCodes.NotADocument => "The Paperless did not send a document.",
        _ => "The Paperless gave no usable answer.",
    });

    // ---- reading the answers ----

    private static string Join(IEnumerable<long> ids) => string.Join(',', ids.Distinct().Select(i => i.ToString(CultureInfo.InvariantCulture)));

    private static async Task<int> FillAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        var n = 0;
        while (n < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(n), ct);
            if (read == 0) break;
            n += read;
        }
        return n;
    }

    private static string? Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long? Number(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : null;

    private static string? ValueText(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.String => v.GetString(),
        _ => v.GetRawText(),
    };

    private static PaperlessSummary? Summary(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object || Number(e, "id") is not { } id) return null;
        // "created" is a date in newer versions and a date with a time in older ones; "modified" always has a time; Npgsql writes only UTC, so it is converted here
        DateOnly? created = Text(e, "created") is { Length: >= 10 } c && DateOnly.TryParseExact(c[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        DateTimeOffset? modified = Text(e, "modified") is { } m && DateTimeOffset.TryParse(m, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t.ToUniversalTime() : null;
        var tags = new List<long>();
        if (e.TryGetProperty("tags", out var tagList) && tagList.ValueKind == JsonValueKind.Array)
            foreach (var tag in tagList.EnumerateArray()) if (tag.ValueKind == JsonValueKind.Number && tag.TryGetInt64(out var tagId)) tags.Add(tagId);
        return new PaperlessSummary(id, Text(e, "title") is { Length: > 0 } title ? title : $"Document {id}", created, modified, Number(e, "document_type"), Number(e, "correspondent"), tags);
    }

    /// <summary>The number of the next page from the <c>next</c> link, read as text and nothing else of it: its host, path and other parts are never used.</summary>
    private static int? NextPage(JsonElement root, int current)
    {
        var link = Text(root, "next");
        var q = link?.IndexOf('?') ?? -1;
        if (link is null || q < 0) return null;
        foreach (var pair in link[(q + 1)..].Split('&'))
            if (pair.StartsWith("page=", StringComparison.Ordinal) && int.TryParse(pair.AsSpan(5), NumberStyles.None, CultureInfo.InvariantCulture, out var page) && page > current && page <= 100_000) return page;
        return null;
    }

    private static string FileNameOf(HttpResponseMessage response, long id, string type)
    {
        var raw = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        var name = FileNames.Clean(raw);
        if (!string.IsNullOrEmpty(raw) && name != FileNames.Fallback) return name;
        return $"paperless-{id.ToString(CultureInfo.InvariantCulture)}" + type switch { "application/pdf" => ".pdf", "image/jpeg" => ".jpg", "image/png" => ".png", _ => ".webp" };
    }

    /// <summary>An answer is read through a bounded stream: <c>MaxResponseContentBufferSize</c> only limits an answer the client buffers itself, so a server could otherwise send an answer as large as memory. Copy of Finanzen's.</summary>
    private static class BoundedBody
    {
        public static async Task<byte[]?> ReadAsync(HttpContent content, int max, CancellationToken ct)
        {
            if (content.Headers.ContentLength > max) return null;
            await using var stream = await content.ReadAsStreamAsync(ct);
            using var kept = new MemoryStream();
            var buffer = new byte[16 * 1024];
            int n;
            while ((n = await stream.ReadAsync(buffer, ct)) > 0)
            {
                if (kept.Length + n > max) return null;
                kept.Write(buffer, 0, n);
            }
            return kept.ToArray();
        }
    }
}
