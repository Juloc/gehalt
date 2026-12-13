using Base.Web.Files;
using Gehalt.Integrations.Paperless;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Gehalt.Tests;

/// <summary>The app of the Paperless tests: a fake source in place of the network, a place for the files of its own, a list of every log line, and an observer that notes which files were stored.</summary>
public sealed class PaperlessApp : SalaryApp
{
    private readonly string _data = Path.Combine(AppContext.BaseDirectory, "data-" + Guid.NewGuid().ToString("N"));

    public FakePaperless Source { get; } = new();
    public CapturedLog Log { get; } = new();
    public StoredNotes Stored { get; } = new();
    public string DataFolder => _data;

    protected override void Configure(WebApplicationBuilder builder)
    {
        builder.Configuration["BASE_DATA"] = _data;
        // registered before the app's own TryAdd, so the fake wins
        builder.Services.AddSingleton<IPaperlessSource>(Source);
        builder.Services.AddSingleton<IFileObserver>(Stored);
        builder.Logging.ClearProviders();
        builder.Logging.SetMinimumLevel(LogLevel.Trace);
        builder.Logging.AddProvider(Log);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        if (Directory.Exists(_data)) Directory.Delete(_data, recursive: true);
    }

    /// <summary>Every file under the file store, the temporary folder included: what a refused save must not leave behind.</summary>
    public int FilesOnDisk() => Directory.Exists(Path.Combine(_data, "files")) ? Directory.EnumerateFiles(Path.Combine(_data, "files"), "*", SearchOption.AllDirectories).Count() : 0;
}

/// <summary>A Paperless that is made of lists: it answers what the test put in, and writes down the token of every call so a test sees which token the reader was given.</summary>
public sealed class FakePaperless : IPaperlessSource
{
    private readonly object _lock = new();
    public List<PaperlessName> DocumentTypes { get; } = [];
    public List<PaperlessSummary> Documents { get; } = [];
    public Base.Core.Error? Failure { get; set; }
    public List<(string Call, string Address, string Token)> Calls { get; } = [];
    public PaperlessQuery? LastQuery { get; set; }

    public void Reset()
    {
        DocumentTypes.Clear();
        Documents.Clear();
        Calls.Clear();
        Failure = null;
        LastQuery = null;
    }

    private Base.Core.Result<T> Note<T>(string call, PaperlessTarget target, Func<T> make)
    {
        lock (_lock) Calls.Add((call, target.Address.GetLeftPart(UriPartial.Authority), target.Token));
        if (Failure is { } f) return f;
        return make();
    }

    public Task<Base.Core.Result<PaperlessListPage>> ListAsync(PaperlessTarget target, PaperlessQuery query, int page, CancellationToken ct)
    {
        LastQuery = query;
        return Task.FromResult(Note("list", target, () => new PaperlessListPage(Documents.Where(d => query.DocumentTypeIds is null || (d.DocumentType is { } t && query.DocumentTypeIds.Contains(t))).ToList(), Documents.Count, null)));
    }

    public Task<Base.Core.Result<PaperlessDocument>> GetAsync(PaperlessTarget target, long id, CancellationToken ct) =>
        Task.FromResult(Note("get", target, () => new PaperlessDocument(Documents.First(d => d.Id == id), "text", null, [])));

    public Task<Base.Core.Result<PaperlessFile>> DownloadAsync(PaperlessTarget target, long id, bool original, CancellationToken ct) =>
        Task.FromResult(Note("download", target, () => new PaperlessFile("%PDF-1.7 made-up"u8.ToArray(), "application/pdf", "a.pdf")));

    public Task<Base.Core.Result<IReadOnlyList<PaperlessName>>> NamesAsync(PaperlessTarget target, PaperlessNameKind kind, CancellationToken ct) =>
        Task.FromResult(Note<IReadOnlyList<PaperlessName>>("names:" + kind, target, () => kind == PaperlessNameKind.DocumentTypes ? [.. DocumentTypes] : [new(1, "Made-up")]));

    public Task<Base.Core.Result<PaperlessInfo>> TestAsync(PaperlessTarget target, CancellationToken ct) =>
        Task.FromResult(Note("test", target, () => new PaperlessInfo("2.14.7")));
}

/// <summary>Everything the app logs, with its exceptions, as one text each.</summary>
public sealed class CapturedLog : ILoggerProvider
{
    private readonly List<string> _lines = [];

    public IReadOnlyList<string> Lines { get { lock (_lines) return [.. _lines]; } }

    public ILogger CreateLogger(string categoryName) => new Writer(this, categoryName);

    public void Dispose() { }

    private sealed class Writer(CapturedLog log, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var text = $"{category}: {formatter(state, exception)} {exception}";
            if (state is IEnumerable<KeyValuePair<string, object?>> values) text += " " + string.Join(" ", values.Select(v => $"{v.Key}={v.Value}"));
            lock (log._lines) log._lines.Add(text);
        }
    }
}

/// <summary>The files that were stored, as the observers of the file part hear of them.</summary>
public sealed class StoredNotes : IFileObserver
{
    private readonly List<(Guid Id, Guid User, string OwnerKey, string MediaType, string Path)> _stored = [];

    public IReadOnlyList<(Guid Id, Guid User, string OwnerKey, string MediaType, string Path)> Stored { get { lock (_stored) return [.. _stored]; } }

    public ValueTask SavedAsync(Base.Accounts.StoredFile file, string path, CancellationToken ct)
    {
        lock (_stored) _stored.Add((file.Id, file.UserId, file.OwnerKey, file.MediaType, path));
        return ValueTask.CompletedTask;
    }

    public ValueTask RemovedAsync(Guid id, CancellationToken ct) => ValueTask.CompletedTask;
}
