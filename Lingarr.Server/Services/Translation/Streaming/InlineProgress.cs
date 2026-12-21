namespace Lingarr.Server.Services.Translation.Streaming;

/// <summary>
/// An <see cref="IProgress{T}"/> that runs its handler on the reporting thread, in report order.
/// </summary>
/// <remarks>
/// <see cref="Progress{T}"/> posts each report to the thread pool, which can reorder them. Reports here
/// must arrive in the order the stream produced them, so the handler runs inline and must stay quick.
/// </remarks>
internal sealed class InlineProgress<T>(Action<T> handler) : IProgress<T>
{
    public void Report(T value) => handler(value);
}
