using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Lingarr.Server.Services.Translation.Streaming;
using Lingarr.Server.Tests.Data;
using Xunit;

namespace Lingarr.Server.Tests.Services.Translation;

public class GeminiStreamAccumulatorTests
{
    [Fact]
    public async Task AccumulateAsync_WhenGenerationEndsNormally_ReportsStop()
    {
        using var response = SseTestHelper.CreateGeminiSseResponseMessage(
            "[{\"position\":1}]",
            promptTokens: 40,
            completionTokens: 9,
            totalTokens: 49);

        var result = await GeminiStreamAccumulator.AccumulateAsync(response, CancellationToken.None);

        Assert.Equal("[{\"position\":1}]", result.Content);
        Assert.Equal(40, result.PromptTokens);
        Assert.Equal(9, result.CompletionTokens);
        Assert.Equal(49, result.TotalTokens);
        Assert.Equal("STOP", result.FinishReason);
        Assert.True(result.StoppedNormally);
        Assert.Null(result.BlockReason);
        Assert.Null(result.StreamError);
    }

    [Fact]
    public async Task AccumulateAsync_CountsThinkingTokensAsOutput()
    {
        // Gemini bills the thinking it did on top of the visible answer, and reports it separately.
        using var response = SseResponse(
            """{"candidates":[{"content":{"parts":[{"text":"Hi"}]}}],"usageMetadata":{"promptTokenCount":40,"candidatesTokenCount":9,"thoughtsTokenCount":300,"totalTokenCount":349}}""",
            """{"candidates":[{"finishReason":"STOP"}],"usageMetadata":{"promptTokenCount":40,"candidatesTokenCount":9,"totalTokenCount":349}}""");

        var result = await GeminiStreamAccumulator.AccumulateAsync(response, CancellationToken.None);

        Assert.Equal(309, result.CompletionTokens);
        Assert.Equal(349, result.TotalTokens);
        Assert.Equal(40, result.PromptTokens);
    }

    [Fact]
    public async Task AccumulateAsync_WhenTheAnswerIsEmptyButTheModelThought_StillCountsTheThinking()
    {
        using var response = SseResponse(
            """{"candidates":[{"finishReason":"MAX_TOKENS"}],"usageMetadata":{"promptTokenCount":40,"thoughtsTokenCount":63853,"totalTokenCount":63893}}""");

        var result = await GeminiStreamAccumulator.AccumulateAsync(response, CancellationToken.None);

        Assert.Equal(63853, result.CompletionTokens);
    }

    [Fact]
    public async Task AccumulateAsync_WhenNoOutputTokensAreReported_ReportsNone()
    {
        using var response = SseResponse(
            """{"candidates":[{"content":{"parts":[{"text":"Hi"}]},"finishReason":"STOP"}]}""");

        var result = await GeminiStreamAccumulator.AccumulateAsync(response, CancellationToken.None);

        Assert.Null(result.CompletionTokens);
    }

    private static HttpResponseMessage SseResponse(params string[] events)
    {
        var body = new StringBuilder();
        foreach (var json in events)
        {
            body.Append("data: ").Append(json).Append("\n\n");
        }

        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body.ToString(), Encoding.UTF8, "text/event-stream")
        };
    }

    [Fact]
    public async Task AccumulateAsync_WhenGenerationHitsTheTokenLimit_ReportsMaxTokens()
    {
        using var response = SseTestHelper.CreateGeminiSseResponseMessage(
            "[{\"position\":1",
            finishReason: "MAX_TOKENS");

        var result = await GeminiStreamAccumulator.AccumulateAsync(response, CancellationToken.None);

        Assert.Equal("[{\"position\":1", result.Content);
        Assert.Equal("MAX_TOKENS", result.FinishReason);
        Assert.False(result.StoppedNormally);
    }

    [Fact]
    public async Task AccumulateAsync_WhenStreamEndsWithoutAFinishReason_ReportsNone()
    {
        using var response = SseTestHelper.CreateGeminiSseResponseMessage(
            "[{\"position\":1",
            finishReason: null);

        var result = await GeminiStreamAccumulator.AccumulateAsync(response, CancellationToken.None);

        Assert.Null(result.FinishReason);
        Assert.False(result.StoppedNormally);
    }

    [Fact]
    public async Task AccumulateAsync_WhenThePromptIsBlocked_ReportsTheBlockReason()
    {
        const string sse =
            "data: {\"promptFeedback\":{\"blockReason\":\"PROHIBITED_CONTENT\"}," +
            "\"usageMetadata\":{\"promptTokenCount\":40,\"totalTokenCount\":40}}\n\n";
        using var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(sse, Encoding.UTF8, "text/event-stream")
        };

        var result = await GeminiStreamAccumulator.AccumulateAsync(response, CancellationToken.None);

        Assert.Equal(string.Empty, result.Content);
        Assert.Equal("PROHIBITED_CONTENT", result.BlockReason);
        Assert.Null(result.FinishReason);
        Assert.Equal(40, result.PromptTokens);
    }

    [Theory]
    [InlineData("{\"error\":{\"code\":503,\"message\":\"The model is overloaded.\",\"status\":\"UNAVAILABLE\"}}")]
    [InlineData("[{\"error\":{\"code\":503,\"message\":\"The model is overloaded.\",\"status\":\"UNAVAILABLE\"}}]")]
    public async Task AccumulateAsync_WhenGeminiSendsAnErrorInsideTheStream_ReportsIt(string errorEvent)
    {
        var sse =
            "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"partial\"}]}}]}\n\n" +
            $"data: {errorEvent}\n\n";
        using var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(sse, Encoding.UTF8, "text/event-stream")
        };

        var result = await GeminiStreamAccumulator.AccumulateAsync(response, CancellationToken.None);

        Assert.Equal("code=503 status=UNAVAILABLE message=The model is overloaded.", result.StreamError);
        Assert.Equal("partial", result.Content);
        Assert.Null(result.FinishReason);
    }

    [Theory]
    [InlineData("null", null)]
    [InlineData("{}", null)]
    [InlineData("\"quota exceeded\"", "\"quota exceeded\"")]
    public async Task AccumulateAsync_ForOtherErrorValues_ReportsOnlyRealErrors(string errorValue, string? expected)
    {
        var sse =
            $"data: {{\"error\":{errorValue},\"candidates\":[{{\"content\":{{\"parts\":[{{\"text\":\"done\"}}]}},\"finishReason\":\"STOP\"}}]}}\n\n";
        using var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(sse, Encoding.UTF8, "text/event-stream")
        };

        var result = await GeminiStreamAccumulator.AccumulateAsync(response, CancellationToken.None);

        Assert.Equal(expected, result.StreamError);
        Assert.Equal("done", result.Content);
        Assert.True(result.StoppedNormally);
    }

    [Fact]
    public async Task AccumulateAsync_WhenALaterEventHasAnEmptyError_KeepsTheEarlierError()
    {
        const string sse =
            "data: {\"error\":{\"code\":503,\"status\":\"UNAVAILABLE\"}}\n\n" +
            "data: {\"error\":null}\n\n";
        using var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(sse, Encoding.UTF8, "text/event-stream")
        };

        var result = await GeminiStreamAccumulator.AccumulateAsync(response, CancellationToken.None);

        Assert.Equal("code=503 status=UNAVAILABLE", result.StreamError);
    }

    [Fact]
    public async Task AccumulateAsync_WhenTheStreamErrorMessageIsLong_CutsItShort()
    {
        var sse = $"data: {{\"error\":{{\"message\":\"{new string('x', 1000)}\"}}}}\n\n";
        using var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(sse, Encoding.UTF8, "text/event-stream")
        };

        var result = await GeminiStreamAccumulator.AccumulateAsync(response, CancellationToken.None);

        Assert.Equal($"message={new string('x', 300)}…", result.StreamError);
    }
}
