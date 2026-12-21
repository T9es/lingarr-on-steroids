using System.Diagnostics;

namespace Lingarr.Server.Services.Translation.Streaming;

/// <summary>
/// Publishes progress that arrives faster than it can be sent: one publish at a time, in order, newest
/// value only, and never closer together than a minimum spacing.
/// </summary>
/// <remarks>
/// <para>
/// A stream reports from a synchronous read loop, but publishing is a database write plus a SignalR send.
/// Firing those unawaited would let them finish out of order, so the bar could step backwards. Here a
/// single pump publishes the highest value reported so far, and values reported while it is busy are
/// merged into the next publish.
/// </para>
/// <para>
/// The spacing exists because <c>ProgressService</c> silently drops an update that lands inside its
/// throttle window. Waiting that window out ourselves means every publish is really sent, and means the
/// value recorded as "last sent" is true. The clock starts when the publisher is created, so the first
/// publish also stays clear of the update that preceded it.
/// </para>
/// <para>
/// Disposing stops the publisher: anything reported but not yet published is dropped, because the caller
/// is about to publish the authoritative value. A publish already under way is awaited, and when
/// something was published the call waits out the spacing so the caller's next update is not dropped.
/// The publish delegate must not throw.
/// </para>
/// </remarks>
internal sealed class StreamedProgressPublisher : IProgress<int>, IAsyncDisposable
{
    private readonly Func<int, Task> _publish;
    private readonly TimeSpan _minimumSpacing;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();

    private Task _pump = Task.CompletedTask;
    private bool _pumpRunning;
    private bool _disposed;
    private int _highestReported = int.MinValue;
    private int _lastPublished = int.MinValue;
    private long _lastPublishAt = Stopwatch.GetTimestamp();
    private bool _hasPublished;

    public StreamedProgressPublisher(Func<int, Task> publish, TimeSpan minimumSpacing)
    {
        _publish = publish;
        _minimumSpacing = minimumSpacing;
    }

    /// <summary>
    /// Records a progress value. Values that do not beat the highest one so far are ignored, so the
    /// published sequence only ever rises. Returns at once and never publishes on the caller's thread.
    /// </summary>
    public void Report(int percent)
    {
        lock (_gate)
        {
            if (_disposed || percent <= _highestReported)
            {
                return;
            }

            _highestReported = percent;
            if (_pumpRunning)
            {
                return;
            }

            _pumpRunning = true;
            _pump = Task.Run(PumpAsync);
        }
    }

    public async ValueTask DisposeAsync()
    {
        Task pump;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            pump = _pump;
        }

        _stop.Cancel();
        await pump;

        if (_hasPublished)
        {
            await WaitOutSpacingAsync(CancellationToken.None);
        }

        _stop.Dispose();
    }

    private async Task PumpAsync()
    {
        while (true)
        {
            lock (_gate)
            {
                if (_disposed || _highestReported == _lastPublished)
                {
                    _pumpRunning = false;
                    return;
                }
            }

            try
            {
                await WaitOutSpacingAsync(_stop.Token);
            }
            catch (OperationCanceledException)
            {
                // Disposed while waiting: the loop head ends the pump.
                continue;
            }

            int next;
            lock (_gate)
            {
                if (_disposed)
                {
                    _pumpRunning = false;
                    return;
                }

                // Reports that arrived while waiting are merged into this one publish.
                next = _highestReported;
            }

            await _publish(next);

            lock (_gate)
            {
                _lastPublished = next;
            }

            _lastPublishAt = Stopwatch.GetTimestamp();
            _hasPublished = true;
        }
    }

    private Task WaitOutSpacingAsync(CancellationToken cancellationToken)
    {
        var remaining = _minimumSpacing - Stopwatch.GetElapsedTime(_lastPublishAt);
        return remaining > TimeSpan.Zero
            ? Task.Delay(remaining, cancellationToken)
            : Task.CompletedTask;
    }
}
