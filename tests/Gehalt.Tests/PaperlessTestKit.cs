using System.Net;
using Gehalt.Integrations.Paperless;

namespace Gehalt.Tests;

/// <summary>A clock for the waits of the client: every timer fires at once (on another thread) and its time is written down, so a test sees how long the client WOULD have waited without waiting.</summary>
internal sealed class RecordingTime : TimeProvider
{
    private readonly object _lock = new();
    private readonly List<TimeSpan> _waits = [];

    public override DateTimeOffset GetUtcNow() => new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);

    public IReadOnlyList<TimeSpan> Waits { get { lock (_lock) return [.. _waits]; } }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        lock (_lock) _waits.Add(dueTime);
        ThreadPool.QueueUserWorkItem(_ => callback(state));
        return new Spent();
    }

    private sealed class Spent : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => true;
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

/// <summary>The handler that stands in for the network: answers each request by a function, writes the requests down and counts how many are in flight at once.</summary>
internal sealed class FakeHandler(Func<HttpRequestMessage, int, Task<HttpResponseMessage>> answer) : HttpMessageHandler
{
    private int _inFlight, _max, _calls;
    private readonly List<(Uri Uri, string? Authorization)> _requests = [];

    public int MaxInFlight => Volatile.Read(ref _max);
    public int Calls => Volatile.Read(ref _calls);
    public IReadOnlyList<(Uri Uri, string? Authorization)> Requests { get { lock (_requests) return [.. _requests]; } }

    public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : this((r, _) => Task.FromResult(answer(r))) { }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        lock (_requests) _requests.Add((request.RequestUri!, request.Headers.Authorization?.ToString()));
        var call = Interlocked.Increment(ref _calls);
        var now = Interlocked.Increment(ref _inFlight);
        int seen;
        while ((seen = Volatile.Read(ref _max)) < now && Interlocked.CompareExchange(ref _max, now, seen) != seen) { }
        try { return await answer(request, call); }
        finally { Interlocked.Decrement(ref _inFlight); }
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
}

/// <summary>A body of a given length that is made while it is read and cannot be asked for its length, and counts what was taken: a download is judged by its first bytes and cut at the limit without reading all of it.</summary>
internal sealed class LazyStream(byte[] prefix, long total) : Stream
{
    private long _position;

    public long Served => _position;
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => _position; set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        var n = (int)Math.Min(buffer.Length, total - _position);
        for (var i = 0; i < n; i++) buffer[i] = _position + i < prefix.Length ? prefix[_position + i] : (byte)'x';
        _position += n;
        return n;
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => ValueTask.FromResult(Read(buffer.Span));
}
