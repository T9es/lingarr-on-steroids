namespace Lingarr.Server.Services.Translation.Streaming;

/// <summary>
/// Counts how many translated lines have fully arrived while a provider is still streaming its JSON
/// response, so progress can follow the stream instead of waiting for the whole batch.
/// </summary>
/// <remarks>
/// Every provider answers with an array of line objects, either bare (<c>[{...},{...}]</c>) or wrapped
/// (<c>{"translations":[{...},{...}]}</c>). A line counts once its closing brace has arrived. The scan
/// keeps its state between chunks, so a chunk may end anywhere, even in the middle of an escape sequence.
/// The count is advisory: malformed input never throws, it just counts what it can recognise.
/// </remarks>
internal sealed class StreamedItemCounter
{
    private readonly IProgress<int>? _progress;
    private readonly Stack<char> _openContainers = new();
    private int _openArrays;
    private bool _insideString;
    private bool _escaped;

    public StreamedItemCounter(IProgress<int>? progress = null)
    {
        _progress = progress;
    }

    /// <summary>Lines that have fully arrived so far.</summary>
    public int Count { get; private set; }

    /// <summary>
    /// Feeds the next piece of the streamed response. Reports the new total once, after the piece,
    /// when it finished at least one more line.
    /// </summary>
    public void Append(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var countBefore = Count;
        foreach (var character in text)
        {
            Consume(character);
        }

        if (Count > countBefore)
        {
            _progress?.Report(Count);
        }
    }

    private void Consume(char character)
    {
        if (_insideString)
        {
            ConsumeInsideString(character);
            return;
        }

        switch (character)
        {
            case '"':
                _insideString = true;
                break;
            case '{':
                _openContainers.Push('{');
                break;
            case '[':
                _openContainers.Push('[');
                _openArrays++;
                break;
            case '}':
                CloseObject();
                break;
            case ']':
                CloseArray();
                break;
        }
    }

    private void ConsumeInsideString(char character)
    {
        if (_escaped)
        {
            _escaped = false;
        }
        else if (character == '\\')
        {
            _escaped = true;
        }
        else if (character == '"')
        {
            _insideString = false;
        }
    }

    private void CloseObject()
    {
        if (!_openContainers.TryPeek(out var innermost) || innermost != '{')
        {
            return;
        }

        _openContainers.Pop();

        // A line is an object that sits directly in the response's outermost array. Objects nested
        // inside a line, or inside an array within a line, belong to that line.
        var sitsInOutermostArray = _openContainers.TryPeek(out var parent) && parent == '[' && _openArrays == 1;
        if (sitsInOutermostArray)
        {
            Count++;
        }
    }

    private void CloseArray()
    {
        if (!_openContainers.TryPeek(out var innermost) || innermost != '[')
        {
            return;
        }

        _openContainers.Pop();
        _openArrays--;
    }
}
