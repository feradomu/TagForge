using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http;

namespace CueForge.Services;

/// <summary>Fila opcional para consultas externas: limita concorrência, chamadas e repetições.</summary>
public sealed class OnlineQueryQueue : IDisposable
{
    private readonly SemaphoreSlim _concurrency;
    private readonly TimeSpan _minimumInterval;
    private readonly TimeSpan _timeout;
    private readonly int _maxRetries;
    private readonly object _rateGate = new();
    private DateTime _lastRequestUtc = DateTime.MinValue;
    private bool _paused;
    private long _calls;
    private long _bytes;
    private long _failures;
    private long _rateLimited;
    private long _elapsedTicks;

    public OnlineQueryQueue(int maxCallsPerMinute = 30, int maxConcurrent = 2,
        TimeSpan? timeout = null, int maxRetries = 2)
    {
        if (maxCallsPerMinute <= 0) throw new ArgumentOutOfRangeException(nameof(maxCallsPerMinute));
        if (maxConcurrent <= 0) throw new ArgumentOutOfRangeException(nameof(maxConcurrent));
        _concurrency = new SemaphoreSlim(maxConcurrent, maxConcurrent);
        _minimumInterval = TimeSpan.FromMinutes(1d / maxCallsPerMinute);
        _timeout = timeout ?? TimeSpan.FromSeconds(5);
        _maxRetries = Math.Max(0, maxRetries);
    }

    public bool IsPaused { get { lock (_rateGate) return _paused; } }
    public OnlineQueryMetrics Metrics => new(Interlocked.Read(ref _calls), Interlocked.Read(ref _bytes),
        Interlocked.Read(ref _failures), Interlocked.Read(ref _rateLimited),
        TimeSpan.FromTicks(Interlocked.Read(ref _elapsedTicks)));

    public void Pause() { lock (_rateGate) _paused = true; }
    public void Resume() { lock (_rateGate) _paused = false; }

    public async Task<T> EnqueueAsync<T>(Func<HttpClient, CancellationToken, Task<HttpResponseMessage>> request,
        Func<HttpContent, CancellationToken, Task<T>> read, HttpClient? client = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(read);
        await _concurrency.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                await WaitForTurnAsync(cancellationToken).ConfigureAwait(false);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(_timeout);
                var watch = Stopwatch.StartNew();
                try
                {
                    using var response = await request(client ?? SharedClient, timeout.Token).ConfigureAwait(false);
                    Interlocked.Increment(ref _calls);
                    if (response.Content.Headers.ContentLength is long length) Interlocked.Add(ref _bytes, length);
                    Interlocked.Add(ref _elapsedTicks, watch.Elapsed.Ticks);
                    if (response.StatusCode == (HttpStatusCode)429)
                    {
                        Interlocked.Increment(ref _rateLimited);
                        if (attempt < _maxRetries) { await BackoffAsync(attempt, cancellationToken).ConfigureAwait(false); continue; }
                    }
                    response.EnsureSuccessStatusCode();
                    return await read(response.Content, timeout.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when ((ex is HttpRequestException or TimeoutException or TaskCanceledException) && attempt < _maxRetries)
                {
                    Interlocked.Increment(ref _failures);
                    await BackoffAsync(attempt, cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    Interlocked.Increment(ref _failures);
                    throw;
                }
            }
        }
        finally { _concurrency.Release(); }
    }

    private async Task WaitForTurnAsync(CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            TimeSpan delay;
            lock (_rateGate)
            {
                if (_paused) { delay = TimeSpan.FromMilliseconds(100); }
                else
                {
                    delay = _lastRequestUtc == DateTime.MinValue ? TimeSpan.Zero : _minimumInterval - (DateTime.UtcNow - _lastRequestUtc);
                    if (delay <= TimeSpan.Zero) { _lastRequestUtc = DateTime.UtcNow; return; }
                }
            }
            await Task.Delay(delay, token).ConfigureAwait(false);
        }
    }

    private static Task BackoffAsync(int attempt, CancellationToken token) =>
        Task.Delay(TimeSpan.FromMilliseconds(Math.Min(4000, 250 * Math.Pow(2, attempt))), token);

    public void Dispose() => _concurrency.Dispose();
    private static readonly HttpClient SharedClient = new() { Timeout = Timeout.InfiniteTimeSpan };
}

public sealed record OnlineQueryMetrics(long Calls, long BytesReceived, long Failures, long RateLimited, TimeSpan Elapsed);
