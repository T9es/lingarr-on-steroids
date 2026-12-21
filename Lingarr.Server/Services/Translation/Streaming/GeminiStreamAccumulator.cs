using System.Net;
using System.Text;
using System.Text.Json;

namespace Lingarr.Server.Services.Translation.Streaming;

/// <summary>
/// One streamed Gemini response, accumulated.
/// </summary>
/// <param name="Content">The concatenated text of every streamed part.</param>
/// <param name="PromptTokens">usageMetadata.promptTokenCount, when present.</param>
/// <param name="CompletionTokens">Output tokens as Gemini bills them: usageMetadata.candidatesTokenCount plus
/// thoughtsTokenCount, when either is present.</param>
/// <param name="TotalTokens">usageMetadata.totalTokenCount, when present.</param>
/// <param name="FinishReason">The first candidate's finishReason, or null when the stream ended without one.</param>
/// <param name="BlockReason">promptFeedback.blockReason when Gemini refused the prompt, otherwise null.</param>
/// <param name="StreamError">The last error Gemini sent inside the stream, described as
/// "code=… status=… message=…", or null when it sent none.</param>
/// <param name="StreamErrorStatus">The HTTP status that last error stands for, or null when it sent none or
/// the error names no known status.</param>
public sealed record GeminiStreamResult(
    string Content,
    int? PromptTokens,
    int? CompletionTokens,
    int? TotalTokens,
    string? FinishReason,
    string? BlockReason,
    string? StreamError,
    HttpStatusCode? StreamErrorStatus = null)
{
    /// <summary>
    /// True when Gemini reported that generation ended normally.
    /// </summary>
    public bool StoppedNormally => string.Equals(FinishReason, "STOP", StringComparison.Ordinal);
}

/// <summary>
/// Accumulates Server-Sent Events from Google Gemini's streamGenerateContent endpoint
/// into a full response content string and captures token usage and why generation ended.
/// Gemini returns SSE with candidates[].content.parts[].text chunks.
/// End-of-stream is signaled by an empty parts array or end of SSE.
/// </summary>
public static class GeminiStreamAccumulator
{
    private const int MaxStreamErrorMessageLength = 300;

    /// <summary>
    /// Accumulates a streaming Gemini response into full content, token usage and finish reason.
    /// The stream is fully consumed — response.EnsureSuccessStatusCode() MUST be called first.
    /// </summary>
    /// <param name="response">The HTTP response (ResponseHeadersRead must have been used).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="linesReceived">Optional. Told how many translated lines have fully arrived so far, as
    /// they arrive, before the stream ends.</param>
    /// <returns>
    /// The accumulated response. Token values and reasons are null when not present in the stream.
    /// </returns>
    public static async Task<GeminiStreamResult> AccumulateAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken,
        IProgress<int>? linesReceived = null)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var reader = new SseReader(stream);
        var contentBuilder = new StringBuilder(4096);
        var lineCounter = new StreamedItemCounter(linesReceived ?? StreamingProgress.Current);

        int? promptTokens = null;
        int? completionTokens = null;
        int? thoughtsTokens = null;
        int? totalTokens = null;
        string? finishReason = null;
        string? blockReason = null;
        string? streamError = null;
        HttpStatusCode? streamErrorStatus = null;

        await foreach (var sseEvent in reader.ReadAsync(cancellationToken))
        {
            if (string.IsNullOrEmpty(sseEvent.Data))
            {
                continue;
            }

            // Gemini sometimes wraps the payload in an array (final chunk with usageMetadata)
            // or returns a single JSON object
            using var json = JsonDocument.Parse(sseEvent.Data);
            var root = json.RootElement;

            // Handle array wrapper: [{"candidates":[...],"usageMetadata":{...}}]
            if (root.ValueKind == JsonValueKind.Array)
            {
                if (root.GetArrayLength() == 0)
                {
                    continue;
                }

                root = root[0];
            }

            // Extract token usage from final chunk
            if (root.TryGetProperty("usageMetadata", out var usageMetadata) &&
                usageMetadata.ValueKind == JsonValueKind.Object)
            {
                ExtractTokenCount(usageMetadata, "promptTokenCount", out promptTokens);
                ExtractTokenCount(usageMetadata, "candidatesTokenCount", out completionTokens);
                ExtractTokenCount(usageMetadata, "thoughtsTokenCount", out var reportedThoughtsTokens);
                // Gemini repeats usageMetadata on later chunks; one that leaves the thinking out
                // must not erase what an earlier chunk reported.
                thoughtsTokens = reportedThoughtsTokens ?? thoughtsTokens;
                ExtractTokenCount(usageMetadata, "totalTokenCount", out totalTokens);
            }

            if (root.TryGetProperty("promptFeedback", out var promptFeedback))
            {
                blockReason = ReadString(promptFeedback, "blockReason") ?? blockReason;
            }

            if (root.TryGetProperty("error", out var error) &&
                DescribeStreamError(error) is { } errorDescription)
            {
                streamError = errorDescription;
                streamErrorStatus = ReadStreamErrorStatus(error);
            }

            // Extract text content
            if (root.TryGetProperty("candidates", out var candidates) &&
                candidates.ValueKind == JsonValueKind.Array &&
                candidates.GetArrayLength() > 0)
            {
                var candidate = candidates[0];
                finishReason = ReadString(candidate, "finishReason") ?? finishReason;

                if (candidate.TryGetProperty("content", out var content) &&
                    content.TryGetProperty("parts", out var parts) &&
                    parts.ValueKind == JsonValueKind.Array)
                {
                    foreach (var part in parts.EnumerateArray())
                    {
                        if (part.TryGetProperty("text", out var text) &&
                            text.ValueKind == JsonValueKind.String)
                        {
                            var answerText = text.GetString();
                            contentBuilder.Append(answerText);
                            lineCounter.Append(answerText);
                        }
                    }
                }
            }
        }

        return new GeminiStreamResult(
            contentBuilder.ToString(),
            promptTokens,
            SumReportedTokens(completionTokens, thoughtsTokens),
            totalTokens,
            finishReason,
            blockReason,
            streamError,
            streamErrorStatus);
    }

    /// <summary>
    /// The HTTP status a Gemini error object stands for: its numeric code, or the status name when
    /// it carries no code.
    /// </summary>
    private static HttpStatusCode? ReadStreamErrorStatus(JsonElement error)
    {
        if (error.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (error.TryGetProperty("code", out var code) &&
            code.ValueKind == JsonValueKind.Number &&
            code.TryGetInt32(out var statusCode))
        {
            return (HttpStatusCode)statusCode;
        }

        return ReadString(error, "status") switch
        {
            "UNAVAILABLE" => HttpStatusCode.ServiceUnavailable,
            "DEADLINE_EXCEEDED" => HttpStatusCode.GatewayTimeout,
            "RESOURCE_EXHAUSTED" => HttpStatusCode.TooManyRequests,
            _ => null
        };
    }

    /// <summary>
    /// "code=… status=… message=…" for a Gemini error object, keeping the parts it has. The
    /// message is cut at <see cref="MaxStreamErrorMessageLength"/> characters. Null for a null or
    /// empty error, which reports nothing.
    /// </summary>
    private static string? DescribeStreamError(JsonElement error)
    {
        if (error.ValueKind == JsonValueKind.Null ||
            (error.ValueKind == JsonValueKind.Object && !error.EnumerateObject().Any()))
        {
            return null;
        }

        if (error.ValueKind != JsonValueKind.Object)
        {
            return Truncate(error.GetRawText());
        }

        var parts = new List<string>(3);
        if (error.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.Number)
        {
            parts.Add($"code={code.GetRawText()}");
        }

        if (ReadString(error, "status") is { } status)
        {
            parts.Add($"status={status}");
        }

        if (ReadString(error, "message") is { } message)
        {
            parts.Add($"message={Truncate(message)}");
        }

        return parts.Count == 0 ? Truncate(error.GetRawText()) : string.Join(' ', parts);
    }

    private static string Truncate(string text)
    {
        return text.Length <= MaxStreamErrorMessageLength
            ? text
            : text[..MaxStreamErrorMessageLength] + "…";
    }

    private static string? ReadString(JsonElement element, string propertyName)
    {
        return element.ValueKind == JsonValueKind.Object &&
               element.TryGetProperty(propertyName, out var property) &&
               property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;
    }

    /// <summary>
    /// Adds counts that Gemini reports separately; null only when it reported none of them.
    /// </summary>
    private static int? SumReportedTokens(int? answerTokens, int? thinkingTokens)
    {
        return answerTokens is null && thinkingTokens is null
            ? null
            : (answerTokens ?? 0) + (thinkingTokens ?? 0);
    }

    private static void ExtractTokenCount(JsonElement element, string propertyName, out int? value)
    {
        if (element.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.Number)
        {
            value = prop.GetInt32();
        }
        else
        {
            value = null;
        }
    }
}
