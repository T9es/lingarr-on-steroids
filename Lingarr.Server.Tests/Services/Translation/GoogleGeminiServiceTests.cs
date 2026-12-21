using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Lingarr.Core.Configuration;
using Lingarr.Core.Entities;
using Lingarr.Core.Enum;
using Lingarr.Server.Exceptions;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Interfaces.Services.Translation;
using Lingarr.Server.Models.Batch;
using Lingarr.Server.Models.FileSystem;
using Lingarr.Server.Tests.Data;
using Lingarr.Server.Services;
using Lingarr.Server.Services.Translation;
using Microsoft.Extensions.Logging;
using Moq;
using Moq.Protected;
using Xunit;
using Xunit.Abstractions;

namespace Lingarr.Server.Tests.Services.Translation;

public class GoogleGeminiServiceTests
{
    private readonly Mock<ISettingService> _settingsMock;
    private readonly Mock<IDashboardService> _dashboardServiceMock;
    private readonly Mock<ILogger<GoogleGeminiService>> _loggerMock;
    private readonly Mock<HttpMessageHandler> _httpMessageHandlerMock;
    private readonly HttpClient _httpClient;
    private readonly GoogleGeminiService _service;
    private readonly ITestOutputHelper _output;

    public GoogleGeminiServiceTests(ITestOutputHelper output)
    {
        _output = output;
        _settingsMock = new Mock<ISettingService>();
        _dashboardServiceMock = new Mock<IDashboardService>();
        _loggerMock = new Mock<ILogger<GoogleGeminiService>>();
        _httpMessageHandlerMock = new Mock<HttpMessageHandler>();
        _httpClient = new HttpClient(_httpMessageHandlerMock.Object);

        _service = new GoogleGeminiService(
            _settingsMock.Object,
            _httpClient,
            _loggerMock.Object,
            _dashboardServiceMock.Object);
    }

    [Fact]
    public async Task TranslateBatchAsync_ShouldRepairTruncatedJson_WhenResponseIsTruncated()
    {
        // Arrange
        var settings = new Dictionary<string, string>
        {
            { SettingKeys.Translation.Gemini.ApiKey, "test-api-key" },
            { SettingKeys.Translation.Gemini.Model, "gemini-pro" },
            { SettingKeys.Translation.AiPrompt, "Translate this." },
            { SettingKeys.Translation.AiContextPrompt, "Context." },
            { SettingKeys.Translation.AiContextPromptEnabled, "false" },
            { SettingKeys.Translation.CustomAiParameters, "[]" },
            { SettingKeys.Translation.RequestTimeout, "30" },
            { SettingKeys.Translation.MaxRetries, "3" },
            { SettingKeys.Translation.RetryDelay, "1000" },
            { SettingKeys.Translation.RetryDelayMultiplier, "2" }
        };

        _settingsMock.Setup(s => s.GetSettings(It.IsAny<IEnumerable<string>>()))
            .ReturnsAsync(settings);

        var batch = new List<BatchSubtitleItem>
        {
            new() { Position = 1, Line = "Hello" },
            new() { Position = 2, Line = "World" }
        };

        // Truncated JSON response
        // Full response would include an exact sourceKey for each translated item.
        var helloKey = SourceKey(1, "Hello");
        var worldKey = SourceKey(2, "World");
        var truncatedJson =
            $"[{{\"position\":1,\"sourceKey\":\"{helloKey}\",\"line\":\"Hola\"}},{{\"position\":2,\"sourceKey\":\"{worldKey}\",\"line\":\"Mun";
        
        var sseContent = SseTestHelper.CreateGeminiSseResponse(truncatedJson,
            promptTokens: 12, completionTokens: 8, totalTokens: 20);

        _httpMessageHandlerMock
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>()
            )
            .ReturnsAsync(new HttpResponseMessage
            {
                StatusCode = HttpStatusCode.OK,
                Content = new StringContent(sseContent, Encoding.UTF8, "text/event-stream")
            });

        // Act
        var result = await _service.TranslateBatchAsync(batch, "en", "es", null, null, CancellationToken.None);

        // Assert
        Assert.NotNull(result);
        Assert.Single(result); // Should contain only the first item which was successfully repaired
        Assert.Equal("Hola", result[1]);
        
        // Verify that warning was logged
        _loggerMock.Verify(
            x => x.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((v, t) => v.ToString()!.Contains("Successfully repaired the truncated JSON")),
                It.IsAny<Exception>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    [Fact]
    public async Task TranslateBatchAsync_ShouldRepairJson_WhenTruncatedInMiddleOfNumber()
    {
        // Arrange
        var settings = new Dictionary<string, string>
        {
            { SettingKeys.Translation.Gemini.ApiKey, "test-api-key" },
            { SettingKeys.Translation.Gemini.Model, "gemini-pro" },
            { SettingKeys.Translation.AiPrompt, "Translate this." },
            { SettingKeys.Translation.AiContextPrompt, "Context." },
            { SettingKeys.Translation.AiContextPromptEnabled, "false" },
            { SettingKeys.Translation.CustomAiParameters, "[]" },
            { SettingKeys.Translation.RequestTimeout, "30" },
            { SettingKeys.Translation.MaxRetries, "3" },
            { SettingKeys.Translation.RetryDelay, "1000" },
            { SettingKeys.Translation.RetryDelayMultiplier, "2" }
        };

        _settingsMock.Setup(s => s.GetSettings(It.IsAny<IEnumerable<string>>()))
            .ReturnsAsync(settings);

        var batch = new List<BatchSubtitleItem>
        {
            new() { Position = 1, Line = "Line 1" },
            new() { Position = 2, Line = "Line 2" }
        };

        // Simulate truncation happening right inside a number, like in Issue #204
        // ...{"position":43
        var lineKey = SourceKey(1, "Line 1");
        var truncatedJson = $"[{{\"position\":1,\"sourceKey\":\"{lineKey}\",\"line\":\"Line 1\"}},{{\"position\":2";
        
        var sseContent = SseTestHelper.CreateGeminiSseResponse(truncatedJson,
            promptTokens: 12, completionTokens: 8, totalTokens: 20);

        _httpMessageHandlerMock
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>()
            )
            .ReturnsAsync(new HttpResponseMessage
            {
                StatusCode = HttpStatusCode.OK,
                Content = new StringContent(sseContent, Encoding.UTF8, "text/event-stream")
            });

        // Act
        var result = await _service.TranslateBatchAsync(batch, "en", "es", null, null, CancellationToken.None);

        // Assert
        Assert.NotNull(result);
        Assert.Single(result); // Should contain only the first item
        Assert.Equal("Line 1", result[1]);
    }

    [Fact]
    public async Task TranslateBatchAsync_RejectsShiftedSourceKeysInsteadOfApplyingWrongText()
    {
        var settings = new Dictionary<string, string>
        {
            { SettingKeys.Translation.Gemini.ApiKey, "test-api-key" },
            { SettingKeys.Translation.Gemini.Model, "gemini-pro" },
            { SettingKeys.Translation.AiPrompt, "Translate this." },
            { SettingKeys.Translation.AiContextPrompt, "Context." },
            { SettingKeys.Translation.AiContextPromptEnabled, "false" },
            { SettingKeys.Translation.CustomAiParameters, "[]" },
            { SettingKeys.Translation.RequestTimeout, "30" },
            { SettingKeys.Translation.MaxRetries, "3" },
            { SettingKeys.Translation.RetryDelay, "1000" },
            { SettingKeys.Translation.RetryDelayMultiplier, "2" }
        };

        _settingsMock.Setup(s => s.GetSettings(It.IsAny<IEnumerable<string>>()))
            .ReturnsAsync(settings);

        var batch = new List<BatchSubtitleItem>
        {
            new() { Position = 1, Line = "LISTEN, EVERYONE." },
            new() { Position = 2, Line = "I SEE THEM." }
        };
        var shiftedJson = JsonSerializer.Serialize(new[]
        {
            new
            {
                position = 1,
                sourceKey = SourceKey(2, "I SEE THEM."),
                line = "WIDZE ICH."
            },
            new
            {
                position = 2,
                sourceKey = SourceKey(2, "I SEE THEM."),
                line = "WIDZE ICH."
            }
        });
        var sseContent = SseTestHelper.CreateGeminiSseResponse(
            shiftedJson,
            promptTokens: 12,
            completionTokens: 8,
            totalTokens: 20);

        _httpMessageHandlerMock
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(new HttpResponseMessage
            {
                StatusCode = HttpStatusCode.OK,
                Content = new StringContent(sseContent, Encoding.UTF8, "text/event-stream")
            });

        var result = await _service.TranslateBatchAsync(batch, "en", "pl", null, null, CancellationToken.None);

        Assert.False(result.ContainsKey(1));
        Assert.Equal("WIDZE ICH.", result[2]);
    }

    [Fact]
    public async Task TranslateAsync_ShouldRetryOnServiceUnavailableAndEventuallySucceed()
    {
        var settings = new Dictionary<string, string>
        {
            { SettingKeys.Translation.Gemini.ApiKey, "test-api-key" },
            { SettingKeys.Translation.Gemini.Model, "gemini-pro" },
            { SettingKeys.Translation.AiPrompt, "Translate this." },
            { SettingKeys.Translation.AiContextPrompt, "Context." },
            { SettingKeys.Translation.AiContextPromptEnabled, "false" },
            { SettingKeys.Translation.CustomAiParameters, "[]" },
            { SettingKeys.Translation.RequestTimeout, "30" },
            { SettingKeys.Translation.MaxRetries, "3" },
            { SettingKeys.Translation.RetryDelay, "0" },
            { SettingKeys.Translation.RetryDelayMultiplier, "2" }
        };

        _settingsMock.Setup(s => s.GetSettings(It.IsAny<IEnumerable<string>>()))
            .ReturnsAsync(settings);

        var unavailableBody = """
            {
              "error": {
                "code": 503,
                "message": "This model is currently experiencing high demand. Please try again later.",
                "status": "UNAVAILABLE"
              }
            }
            """;

        var successBody = JsonSerializer.Serialize(new
        {
            candidates = new[]
            {
                new
                {
                    content = new
                    {
                        parts = new[]
                        {
                            new { text = "Hola" }
                        }
                    }
                }
            }
        });

        _httpMessageHandlerMock
            .Protected()
            .SetupSequence<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(new HttpResponseMessage
            {
                StatusCode = HttpStatusCode.ServiceUnavailable,
                Content = new StringContent(unavailableBody, Encoding.UTF8, "application/json")
            })
            .ReturnsAsync(new HttpResponseMessage
            {
                StatusCode = HttpStatusCode.OK,
                Content = new StringContent(successBody, Encoding.UTF8, "application/json")
            });

        var result = await _service.TranslateAsync(
            "Hello",
            "en",
            "es",
            null,
            null,
            CancellationToken.None);

        Assert.Equal("Hola", result);
        _httpMessageHandlerMock.Protected().Verify(
            "SendAsync",
            Times.Exactly(2),
            ItExpr.IsAny<HttpRequestMessage>(),
            ItExpr.IsAny<CancellationToken>());
    }

    [Fact]
    public async Task TranslateBatchAsync_ShouldRetryOnServiceUnavailableAndEventuallySucceed()
    {
        var settings = new Dictionary<string, string>
        {
            { SettingKeys.Translation.Gemini.ApiKey, "test-api-key" },
            { SettingKeys.Translation.Gemini.Model, "gemini-pro" },
            { SettingKeys.Translation.AiPrompt, "Translate this." },
            { SettingKeys.Translation.AiContextPrompt, "Context." },
            { SettingKeys.Translation.AiContextPromptEnabled, "false" },
            { SettingKeys.Translation.CustomAiParameters, "[]" },
            { SettingKeys.Translation.RequestTimeout, "30" },
            { SettingKeys.Translation.MaxRetries, "3" },
            { SettingKeys.Translation.RetryDelay, "0" },
            { SettingKeys.Translation.RetryDelayMultiplier, "2" }
        };

        _settingsMock.Setup(s => s.GetSettings(It.IsAny<IEnumerable<string>>()))
            .ReturnsAsync(settings);

        var batch = new List<BatchSubtitleItem>
        {
            new() { Position = 1, Line = "Hello" }
        };

        var unavailableBody = """
            {
              "error": {
                "code": 503,
                "message": "This model is currently experiencing high demand. Please try again later.",
                "status": "UNAVAILABLE"
              }
            }
            """;
        var helloKey = SourceKey(1, "Hello");

        var successJson = $"[{{\"position\":1,\"sourceKey\":\"{helloKey}\",\"line\":\"Hola\"}}]";

        _httpMessageHandlerMock
            .Protected()
            .SetupSequence<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(new HttpResponseMessage
            {
                StatusCode = HttpStatusCode.ServiceUnavailable,
                Content = new StringContent(unavailableBody, Encoding.UTF8, "application/json")
            })
            .ReturnsAsync(new HttpResponseMessage
            {
                StatusCode = HttpStatusCode.OK,
                Content = new StringContent(
                    SseTestHelper.CreateGeminiSseResponse(successJson,
                        promptTokens: 12, completionTokens: 8, totalTokens: 20),
                    Encoding.UTF8,
                    "text/event-stream")
            });

        var result = await _service.TranslateBatchAsync(batch, "en", "es", null, null, CancellationToken.None);

        Assert.Single(result);
        Assert.Equal("Hola", result[1]);
        _httpMessageHandlerMock.Protected().Verify(
            "SendAsync",
            Times.Exactly(2),
            ItExpr.IsAny<HttpRequestMessage>(),
            ItExpr.IsAny<CancellationToken>());
    }

    [Fact]
    public async Task TranslateBatchAsync_Integration_LargeBatch_ShouldHandleTruncation()
    {
        // This test reproduces Issue #204 with the REAL API
        // Skips automatically in CI/CD if no API key is set
        var apiKey = Environment.GetEnvironmentVariable("LINGARR_TEST_GEMINI_KEY");
        if (string.IsNullOrEmpty(apiKey))
        {
            _output.WriteLine("⏭️  Skipping integration test - no API key set");
            return; 
        }

        var model = Environment.GetEnvironmentVariable("LINGARR_TEST_GEMINI_MODEL") ?? "gemini-2.5-flash";
        
        var settings = new Dictionary<string, string>
        {
            { SettingKeys.Translation.Gemini.ApiKey, apiKey },
            { SettingKeys.Translation.Gemini.Model, model },
            { SettingKeys.Translation.AiPrompt, "Translate the following subtitles to Spanish. Return JSON." },
            { SettingKeys.Translation.AiContextPrompt, "" },
            { SettingKeys.Translation.AiContextPromptEnabled, "false" },
            { SettingKeys.Translation.CustomAiParameters, "[]" },
            { SettingKeys.Translation.RequestTimeout, "120" },
            { SettingKeys.Translation.MaxRetries, "3" },
            { SettingKeys.Translation.RetryDelay, "1000" },
            { SettingKeys.Translation.RetryDelayMultiplier, "2" }
        };

        _settingsMock.Setup(s => s.GetSettings(It.IsAny<IEnumerable<string>>()))
            .ReturnsAsync(settings);
        
        _settingsMock.Setup(s => s.GetSetting(SettingKeys.Translation.Gemini.ApiKey))
            .ReturnsAsync(apiKey);

        var realHttpClient = new HttpClient();
        var service = new GoogleGeminiService(
            _settingsMock.Object,
            realHttpClient,
            _loggerMock.Object,
            _dashboardServiceMock.Object
        );

        // Create a LARGE batch similar to the bug report (150 items to trigger truncation)
        var batch = new List<BatchSubtitleItem>();
        for (int i = 1; i <= 150; i++)
        {
            batch.Add(new BatchSubtitleItem 
            { 
                Position = i, 
                Line = $"This is a longer subtitle line number {i} that contains more text to simulate real subtitle content and increase the response size which could trigger JSON truncation at token limits." 
            });
        }

        _output.WriteLine($"🔬 Testing large batch translation with {batch.Count} items...");
        _output.WriteLine($"📏 Total input size: ~{batch.Sum(b => b.Line.Length)} characters");

        try 
        {
            var result = await service.TranslateBatchAsync(batch, "en", "es", null, null, CancellationToken.None);

            // Assertions
            Assert.NotNull(result);
            Assert.True(result.Count > 0, "Should return at least some translations");
            
            _output.WriteLine($"✅ Large batch translation succeeded!");
            _output.WriteLine($"📊 Translated {result.Count} out of {batch.Count} items");
            
            // Log sample translations
            _output.WriteLine($"📝 Sample translations (first 3):");
            foreach (var kvp in result.Take(3))
            {
                _output.WriteLine($"  [{kvp.Key}] {kvp.Value.Substring(0, Math.Min(60, kvp.Value.Length))}...");
            }
            
            if (result.Count < batch.Count)
            {
                _output.WriteLine($"⚠️  Note: {batch.Count - result.Count} items were truncated but handled gracefully");
            }
            else
            {
                _output.WriteLine($"🎉 All {result.Count} items translated successfully!");
            }
        }
        catch (Exception ex)
        {
            _output.WriteLine($"❌ TEST FAILED: {ex.Message}");
            throw;
        }
        finally
        {
            realHttpClient.Dispose();
        }
    }

    [Fact]
    public async Task TranslateAsync_ShouldLogGeminiUsageMetadataWithCompletionTokens()
    {
        var settings = new Dictionary<string, string>
        {
            { SettingKeys.Translation.Gemini.ApiKey, "test-api-key" },
            { SettingKeys.Translation.Gemini.Model, "gemini-pro" },
            { SettingKeys.Translation.AiPrompt, "Translate this." },
            { SettingKeys.Translation.AiContextPrompt, "Context." },
            { SettingKeys.Translation.AiContextPromptEnabled, "false" },
            { SettingKeys.Translation.CustomAiParameters, "[]" },
            { SettingKeys.Translation.RequestTimeout, "30" },
            { SettingKeys.Translation.MaxRetries, "3" },
            { SettingKeys.Translation.RetryDelay, "1000" },
            { SettingKeys.Translation.RetryDelayMultiplier, "2" }
        };

        _settingsMock.Setup(s => s.GetSettings(It.IsAny<IEnumerable<string>>()))
            .ReturnsAsync(settings);

        var geminiResponse = new
        {
            candidates = new[]
            {
                new
                {
                    content = new
                    {
                        parts = new[]
                        {
                            new { text = "Hola mundo" }
                        }
                    }
                }
            },
            usageMetadata = new
            {
                promptTokenCount = 123,
                candidatesTokenCount = 45,
                totalTokenCount = 168
            }
        };

        var responseContent = JsonSerializer.Serialize(geminiResponse);

        _httpMessageHandlerMock
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(new HttpResponseMessage
            {
                StatusCode = HttpStatusCode.OK,
                Content = new StringContent(responseContent, Encoding.UTF8, "application/json")
            });

        var result = await _service.TranslateAsync(
            "Hello world",
            "en",
            "es",
            null,
            null,
            CancellationToken.None);

        Assert.Equal("Hola mundo", result);
        _dashboardServiceMock.Verify(
            d => d.LogApiUsage(
                "gemini",
                168,
                It.IsAny<long>(),
                true,
                null,
                123,
                45),
            Times.Once);
    }

    [Fact]
    public async Task TranslateBatchAsync_WhenReplyStopsBeforeTheEnd_LogsTheFinishReasonAndKeepsReturnedLines()
    {
        UseBatchSettings();
        var batch = new List<BatchSubtitleItem>
        {
            new() { Position = 1, Line = "Hello" },
            new() { Position = 2, Line = "World" }
        };
        var replyJson = $"[{{\"position\":1,\"sourceKey\":\"{SourceKey(1, "Hello")}\",\"line\":\"Hola\"}}]";
        RespondWith(SseTestHelper.CreateGeminiSseResponse(replyJson, finishReason: "MAX_TOKENS"));

        var result = await _service.TranslateBatchAsync(batch, "en", "es", null, null, CancellationToken.None);

        Assert.Equal("Hola", Assert.Single(result).Value);
        _loggerMock.Verify(
            logger => logger.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((state, _) => state.ToString()!.Contains("finishReason=MAX_TOKENS")),
                It.IsAny<Exception>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    [Fact]
    public async Task TranslateBatchAsync_WhenGeminiSendsAPermanentErrorInsideTheStream_LogsItAndKeepsReturnedLines()
    {
        UseBatchSettings();
        var batch = new List<BatchSubtitleItem>
        {
            new() { Position = 1, Line = "Hello" },
            new() { Position = 2, Line = "World" }
        };
        var replyJson = $"[{{\"position\":1,\"sourceKey\":\"{SourceKey(1, "Hello")}\",\"line\":\"Hola\"}}]";
        RespondWith(
            SseTestHelper.CreateGeminiSseResponse(replyJson, finishReason: null) +
            "data: {\"error\":{\"code\":400,\"message\":\"Bad request.\",\"status\":\"INVALID_ARGUMENT\"}}\n\n");

        var result = await _service.TranslateBatchAsync(batch, "en", "es", null, null, CancellationToken.None);

        Assert.Equal("Hola", Assert.Single(result).Value);
        _loggerMock.Verify(
            logger => logger.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((state, _) =>
                    state.ToString()!.Contains("sent an error inside the batch reply") &&
                    state.ToString()!.Contains("finishReason=<none>") &&
                    state.ToString()!.Contains("code=400 status=INVALID_ARGUMENT")),
                It.IsAny<Exception>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
        _loggerMock.Verify(
            logger => logger.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((state, _) => state.ToString()!.Contains("ended with finishReason")),
                It.IsAny<Exception>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Never);
    }

    [Fact]
    public async Task TranslateBatchAsync_WhenAnOverloadBreaksOffTheReply_AsksOnlyForTheRemainingLines()
    {
        UseBatchSettings(retryDelay: "0");
        var batch = Batch("Hello", "World", "Goodbye");
        var requests = RespondInOrder(
            Reply(batch, OverloadedStream, (1, "Hola")),
            Reply(batch, "", (2, "Mundo"), (3, "Adiós")));

        var result = await _service.TranslateBatchAsync(
            batch, "en", "es", ["Earlier line"], null, CancellationToken.None);

        Assert.Equal(new Dictionary<int, string> { [1] = "Hola", [2] = "Mundo", [3] = "Adiós" }, result);
        Assert.Equal(2, requests.Count);
        Assert.DoesNotContain(SourceKey(1, "Hello"), requests[1]);
        Assert.Contains(SourceKey(2, "World"), requests[1]);
        Assert.Contains(SourceKey(3, "Goodbye"), requests[1]);
        Assert.Contains("Hello", requests[1]);
        Assert.DoesNotContain("Earlier line", requests[1]);
        _dashboardServiceMock.Verify(
            dashboard => dashboard.LogApiUsage(
                It.IsAny<string>(), 20, It.IsAny<long>(), true, null, 12, 8),
            Times.Exactly(2));
    }

    [Theory]
    [InlineData("")]
    [InlineData("[{\"position\":1,\"sourceKey\":\"abc")]
    [InlineData("[{\"position\":1,\"line\":\"half } a line")]
    public async Task TranslateBatchAsync_WhenAnOverloadBreaksOffBeforeTheFirstLine_TriesAgain(string received)
    {
        UseBatchSettings(retryDelay: "0");
        var batch = Batch("Hello");
        var requests = RespondInOrder(
            SseTestHelper.CreateGeminiSseResponse(received, finishReason: null) + OverloadedStream,
            Reply(batch, "", (1, "Hola")));

        var result = await _service.TranslateBatchAsync(batch, "en", "es", null, null, CancellationToken.None);

        Assert.Equal("Hola", Assert.Single(result).Value);
        Assert.Equal(2, requests.Count);
    }

    [Fact]
    public async Task TranslateBatchAsync_WhenTheRequestAfterAnOverloadFails_KeepsTheLinesAlreadyReceived()
    {
        UseBatchSettings(retryDelay: "0");
        var batch = Batch("Hello", "World");
        RespondInOrder(
            Reply(batch, OverloadedStream, (1, "Hola")),
            SseTestHelper.CreateGeminiSseResponse("not json"));

        var result = await _service.TranslateBatchAsync(batch, "en", "es", null, null, CancellationToken.None);

        Assert.Equal("Hola", Assert.Single(result).Value);
    }

    [Fact]
    public async Task TranslateBatchAsync_WhenOverloadedRepliesStillDeliverLines_DoesNotTripTheCircuitBreaker()
    {
        UseBatchSettings(retryDelay: "0", maxRetries: "10");
        var batch = Batch("One", "Two", "Three", "Four");
        RespondInOrder(
            Reply(batch, OverloadedStream, (1, "Uno")),
            Reply(batch, OverloadedStream, (2, "Dos")),
            Reply(batch, OverloadedStream, (3, "Tres")),
            Reply(batch, "", (4, "Cuatro")));

        var result = await ServiceWithCircuitBreaker()
            .TranslateBatchAsync(batch, "en", "es", null, null, CancellationToken.None);

        Assert.Equal(4, result.Count);
    }

    [Fact]
    public async Task TranslateSubtitlesBatch_WhenGeminiStaysOverloaded_EndsAsAnOutageSoTheRequestPauses()
    {
        UseBatchSettings(retryDelay: "0", maxRetries: "9999");
        RespondWith(SseTestHelper.CreateGeminiSseResponse("", finishReason: null) + OverloadedStream);
        var service = new SubtitleTranslationService(
            ServiceWithCircuitBreaker(),
            Mock.Of<ILogger>(),
            Mock.Of<IProgressService>(),
            new BatchFallbackService(Mock.Of<ILogger<BatchFallbackService>>()),
            new DeferredRepairService(Mock.Of<ILogger<DeferredRepairService>>()));
        var subtitles = Enumerable.Range(1, 3)
            .Select(position => new SubtitleItem
            {
                Position = position,
                Lines = [$"Subtitle line number {position}"],
                PlaintextLines = [$"Subtitle line number {position}"]
            })
            .ToList();

        var failure = await Assert.ThrowsAnyAsync<Exception>(() => service.TranslateSubtitlesBatch(
            subtitles,
            new TranslationRequest
            {
                Id = 1,
                Title = "Episode",
                SourceLanguage = "en",
                TargetLanguage = "pl",
                MediaType = MediaType.Show,
                Status = TranslationStatus.InProgress
            },
            stripSubtitleFormatting: false,
            preserveAssFormatting: false,
            batchSize: 3,
            batchRetryMode: "deferred",
            cancellationToken: CancellationToken.None));

        Assert.True(TranslationFailureClassifier.IsProviderUnavailable(failure), failure.ToString());
    }

    [Fact]
    public async Task TranslateBatchAsync_WhenReplyNamesTheTargetLanguageInWords_DoesNotWarnPerLine()
    {
        UseBatchSettings();
        var batch = new List<BatchSubtitleItem>
        {
            new() { Position = 1, Line = "Hello" },
            new() { Position = 2, Line = "World" }
        };
        var replyJson =
            $"[{{\"position\":1,\"sourceKey\":\"{SourceKey(1, "Hello")}\",\"line\":\"Cześć\",\"language\":\"Polish\"}}," +
            $"{{\"position\":2,\"sourceKey\":\"{SourceKey(2, "World")}\",\"line\":\"Świat\",\"language\":\"Polish\"}}]";
        RespondWith(SseTestHelper.CreateGeminiSseResponse(replyJson));

        var result = await _service.TranslateBatchAsync(batch, "en", "pl", null, null, CancellationToken.None);

        Assert.Equal(2, result.Count);
        _loggerMock.Verify(
            logger => logger.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((state, _) => state.ToString()!.Contains("reported language")),
                It.IsAny<Exception>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Never);
    }

    private const string OverloadedStream =
        "data: {\"error\":{\"code\":503,\"message\":\"The model is overloaded.\",\"status\":\"UNAVAILABLE\"}}\n\n";

    private GoogleGeminiService ServiceWithCircuitBreaker() => new(
        _settingsMock.Object,
        _httpClient,
        _loggerMock.Object,
        _dashboardServiceMock.Object,
        circuitBreaker: new ProviderCircuitBreaker(Mock.Of<ILogger<ProviderCircuitBreaker>>()));

    private static List<BatchSubtitleItem> Batch(params string[] lines) => lines
        .Select((line, index) => new BatchSubtitleItem { Position = index + 1, Line = line })
        .ToList();

    /// <summary>
    /// A streamed reply with the given translations, followed by <paramref name="ending"/>.
    /// </summary>
    private static string Reply(
        List<BatchSubtitleItem> batch,
        string ending,
        params (int Position, string Line)[] translations)
    {
        var json = JsonSerializer.Serialize(translations.Select(translation => new
        {
            position = translation.Position,
            sourceKey = SourceKey(translation.Position, batch[translation.Position - 1].Line),
            line = translation.Line
        }));
        return SseTestHelper.CreateGeminiSseResponse(json, finishReason: ending == "" ? "STOP" : null) + ending;
    }

    /// <summary>
    /// Answers each request with the next reply and returns the list the request bodies are recorded in.
    /// </summary>
    private List<string> RespondInOrder(params string[] replies)
    {
        var requests = new List<string>();
        _httpMessageHandlerMock
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .Returns(async (HttpRequestMessage request, CancellationToken cancellationToken) =>
            {
                requests.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
                return new HttpResponseMessage
                {
                    StatusCode = HttpStatusCode.OK,
                    Content = new StringContent(replies[requests.Count - 1], Encoding.UTF8, "text/event-stream")
                };
            });
        return requests;
    }

    private void UseBatchSettings(string retryDelay = "1000", string maxRetries = "3")
    {
        _settingsMock.Setup(s => s.GetSettings(It.IsAny<IEnumerable<string>>()))
            .ReturnsAsync(new Dictionary<string, string>
            {
                { SettingKeys.Translation.Gemini.ApiKey, "test-api-key" },
                { SettingKeys.Translation.Gemini.Model, "gemini-pro" },
                { SettingKeys.Translation.AiPrompt, "Translate this." },
                { SettingKeys.Translation.AiContextPrompt, "Context." },
                { SettingKeys.Translation.AiContextPromptEnabled, "false" },
                { SettingKeys.Translation.CustomAiParameters, "[]" },
                { SettingKeys.Translation.RequestTimeout, "30" },
                { SettingKeys.Translation.MaxRetries, maxRetries },
                { SettingKeys.Translation.RetryDelay, retryDelay },
                { SettingKeys.Translation.RetryDelayMultiplier, "2" }
            });
    }

    private void RespondWith(string sseContent)
    {
        _httpMessageHandlerMock
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(() => new HttpResponseMessage
            {
                StatusCode = HttpStatusCode.OK,
                Content = new StringContent(sseContent, Encoding.UTF8, "text/event-stream")
            });
    }

    private static string SourceKey(int position, string line)
    {
        return BatchTranslationResponseMapper.GetSourceKey(new BatchSubtitleItem
        {
            Position = position,
            Line = line
        });
    }
}
