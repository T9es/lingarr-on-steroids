using System.Text.Json;
using Lingarr.Server.Models.Integrations.Translation;
using Xunit;

namespace Lingarr.Server.Tests.Services.Translation;

public class GoogleGeminiUsageTests
{
    [Fact]
    public void OutputTokenCount_AddsTheThinkingTokensToTheVisibleAnswer()
    {
        var response = Parse(
            """{"usageMetadata":{"promptTokenCount":40,"candidatesTokenCount":9,"thoughtsTokenCount":300,"totalTokenCount":349}}""");

        Assert.Equal(309, response.UsageMetadata!.OutputTokenCount);
    }

    [Fact]
    public void OutputTokenCount_WhenTheModelDidNotThink_IsTheVisibleAnswer()
    {
        var response = Parse(
            """{"usageMetadata":{"promptTokenCount":40,"candidatesTokenCount":9,"totalTokenCount":49}}""");

        Assert.Equal(9, response.UsageMetadata!.OutputTokenCount);
    }

    private static GeminiResponse Parse(string json) =>
        JsonSerializer.Deserialize<GeminiResponse>(json)!;
}
