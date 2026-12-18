namespace Lingarr.Server.Services.Translation.Streaming;

/// <summary>
/// An ambient channel that carries "N lines received" reports from a provider's response stream back to
/// whoever is waiting on the batch, without widening every translation interface and decorator between them.
/// </summary>
/// <remarks>
/// Progress only observes a translation, it never changes its result, which is why it can travel out of
/// band. The sink is scoped to the calling async flow, so parallel workers each see their own. Only code
/// that opens a scope with <see cref="Begin"/> receives reports; streams read outside one report nothing.
/// </remarks>
internal static class StreamingProgress
{
    private static readonly AsyncLocal<IProgress<int>?> CurrentSink = new();

    /// <summary>The sink for the stream being read in this async flow, or null when nobody is listening.</summary>
    public static IProgress<int>? Current => CurrentSink.Value;

    /// <summary>
    /// Starts listening for stream reports in the current async flow until the returned scope is disposed.
    /// A null sink listens to nothing and leaves any outer scope untouched.
    /// </summary>
    public static IDisposable Begin(IProgress<int>? sink)
    {
        if (sink is null)
        {
            return InertScope.Instance;
        }

        var previous = CurrentSink.Value;
        CurrentSink.Value = sink;
        return new Scope(previous);
    }

    private sealed class Scope(IProgress<int>? previous) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 1)
            {
                return;
            }

            CurrentSink.Value = previous;
        }
    }

    private sealed class InertScope : IDisposable
    {
        public static readonly InertScope Instance = new();

        public void Dispose()
        {
        }
    }
}
