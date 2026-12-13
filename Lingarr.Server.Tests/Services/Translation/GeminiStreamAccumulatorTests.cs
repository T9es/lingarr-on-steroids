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
}
