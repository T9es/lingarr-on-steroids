using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Lingarr.Server.Exceptions;
using Lingarr.Server.Interfaces.Services.Translation;
using Lingarr.Server.Models.Batch;
using Lingarr.Server.Services.Translation;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace Lingarr.Server.Tests.Services.Translation;

public class BatchFallbackServiceTests
{
    private readonly Mock<ILogger<BatchFallbackService>> _loggerMock = new();

    [Fact]
    public async Task TranslateWithFallbackAsync_PartialChunkResults_ShouldRetryMissingItems()
    {
        // Arrange
        var batch = new List<BatchSubtitleItem>
        {
            new() { Position = 1, Line = "Line 1" },
            new() { Position = 2, Line = "Line 2" },
            new() { Position = 3, Line = "Line 3" },
            new() { Position = 4, Line = "Line 4" }
        };

        var batchServiceMock = new Mock<IBatchTranslationService>();

        // First call with full batch returns only a subset of translations (simulating partial failure)
        batchServiceMock
            .Setup(s => s.TranslateBatchAsync(
                It.Is<List<BatchSubtitleItem>>(b => b.Count == 4),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((List<BatchSubtitleItem> b, string _, string _, List<string>? _, List<string>? _, CancellationToken _) =>
                new Dictionary<int, string>
                {
                    { b[0].Position, "T1" },
                    { b[1].Position, "T2" }
                    // Positions 3 and 4 are missing
                });

        // Subsequent calls for single-item chunks succeed fully
        batchServiceMock
            .Setup(s => s.TranslateBatchAsync(
                It.Is<List<BatchSubtitleItem>>(b => b.Count == 1 && b[0].Position == 3),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((List<BatchSubtitleItem> b, string _, string _, List<string>? _, List<string>? _, CancellationToken _) =>
                new Dictionary<int, string> { { b[0].Position, "T3" } });

        batchServiceMock
            .Setup(s => s.TranslateBatchAsync(
                It.Is<List<BatchSubtitleItem>>(b => b.Count == 1 && b[0].Position == 4),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((List<BatchSubtitleItem> b, string _, string _, List<string>? _, List<string>? _, CancellationToken _) =>
                new Dictionary<int, string> { { b[0].Position, "T4" } });

        var service = new BatchFallbackService(_loggerMock.Object);

        // Act
        var result = await service.TranslateWithFallbackAsync(
            batch,
            batchServiceMock.Object,
            sourceLanguage: "en",
            targetLanguage: "es",
            maxSplitAttempts: 3,
            fileIdentifier: "TestFile",
            batchNumber: 1,
            totalBatches: 1,
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(4, result.Count);
        Assert.Equal("T1", result[1]);
        Assert.Equal("T2", result[2]);
        Assert.Equal("T3", result[3]);
        Assert.Equal("T4", result[4]);

        // Verify that we first called with the full batch, then retried smaller chunks
        batchServiceMock.Verify(s => s.TranslateBatchAsync(
                It.Is<List<BatchSubtitleItem>>(b => b.Count == 4),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()),
            Times.Once);

        batchServiceMock.Verify(s => s.TranslateBatchAsync(
                It.Is<List<BatchSubtitleItem>>(b => b.Count == 1 && (b[0].Position == 3 || b[0].Position == 4)),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()),
            Times.Exactly(2));
    }

    [Fact]
    public async Task TranslateWithFallbackAsync_AlwaysMissingItem_ShouldThrowAfterAllAttempts()
    {
        // Arrange
        var batch = new List<BatchSubtitleItem>
        {
            new() { Position = 1, Line = "Line 1" },
            new() { Position = 2, Line = "Line 2" }
        };

        var batchServiceMock = new Mock<IBatchTranslationService>();

        // Always return empty translations for all items in any chunk,
        // simulating a downstream service that never returns usable text
        batchServiceMock
            .Setup(s => s.TranslateBatchAsync(
                It.IsAny<List<BatchSubtitleItem>>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((List<BatchSubtitleItem> chunk, string _, string _, List<string>? _, List<string>? _, CancellationToken _) =>
            {
                return chunk.ToDictionary(item => item.Position, _ => string.Empty);
            });

        var service = new BatchFallbackService(_loggerMock.Object);

        // Act / Assert
        await Assert.ThrowsAsync<BatchFallbackExhaustedException>(() => service.TranslateWithFallbackAsync(
            batch,
            batchServiceMock.Object,
            sourceLanguage: "en",
            targetLanguage: "es",
            maxSplitAttempts: 2,
            fileIdentifier: "TestFile",
            batchNumber: 1,
            totalBatches: 1,
            cancellationToken: CancellationToken.None));

        // We should have attempted translation at least once
        batchServiceMock.Verify(s => s.TranslateBatchAsync(
                It.IsAny<List<BatchSubtitleItem>>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()),
            Times.AtLeastOnce);
    }

    [Fact]
    public async Task TranslateWithFallbackAsync_WhenProviderConfigurationFails_ShouldFailFast()
    {
        var batch = new List<BatchSubtitleItem>
        {
            new() { Position = 1, Line = "Line 1" },
            new() { Position = 2, Line = "Line 2" }
        };

        var batchServiceMock = new Mock<IBatchTranslationService>();
        batchServiceMock
            .Setup(s => s.TranslateBatchAsync(
                It.IsAny<List<BatchSubtitleItem>>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TranslationException("Anthropic API key, model or version is not configured."));

        var service = new BatchFallbackService(_loggerMock.Object);

        var exception = await Assert.ThrowsAsync<TranslationException>(() => service.TranslateWithFallbackAsync(
            batch,
            batchServiceMock.Object,
            sourceLanguage: "en",
            targetLanguage: "es",
            maxSplitAttempts: 3,
            fileIdentifier: "TestFile",
            batchNumber: 1,
            totalBatches: 1,
            cancellationToken: CancellationToken.None));

        Assert.Contains("not configured", exception.Message, StringComparison.OrdinalIgnoreCase);
        batchServiceMock.Verify(s => s.TranslateBatchAsync(
                It.IsAny<List<BatchSubtitleItem>>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task TranslateWithFallbackAsync_WhenProviderIsUnavailable_ShouldPreserveProviderCause()
    {
        var batch = new List<BatchSubtitleItem>
        {
            new() { Position = 1, Line = "Line 1" },
            new() { Position = 2, Line = "Line 2" }
        };

        var batchServiceMock = new Mock<IBatchTranslationService>();
        batchServiceMock
            .Setup(s => s.TranslateBatchAsync(
                It.IsAny<List<BatchSubtitleItem>>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TranslationException(
                "Gemini is temporarily unavailable. Retry limit reached.",
                new HttpRequestException(
                    "Batch translation using Gemini API failed with status 503 (ServiceUnavailable). Response: {\"error\":{\"status\":\"UNAVAILABLE\"}}",
                    null,
                    HttpStatusCode.ServiceUnavailable)));

        var service = new BatchFallbackService(_loggerMock.Object);

        var exception = await Assert.ThrowsAsync<BatchFallbackExhaustedException>(() => service.TranslateWithFallbackAsync(
            batch,
            batchServiceMock.Object,
            sourceLanguage: "en",
            targetLanguage: "es",
            maxSplitAttempts: 2,
            fileIdentifier: "TestFile",
            batchNumber: 1,
            totalBatches: 1,
            cancellationToken: CancellationToken.None));

        Assert.Contains("provider was unavailable", exception.Message);
        Assert.Contains("Gemini is temporarily unavailable", exception.Message);
        Assert.True(TranslationFailureClassifier.IsProviderUnavailable(exception));
    }

    [Fact]
    public async Task TranslateWithFallbackAsync_ContextualRepairItem_PropagatesContextAndFiltersUnexpectedPositions()
    {
        var batchServiceMock = new Mock<IBatchTranslationService>();
        List<string>? capturedPreContext = null;
        List<string>? capturedPostContext = null;

        batchServiceMock
            .Setup(service => service.TranslateBatchAsync(
                It.IsAny<List<BatchSubtitleItem>>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .Callback((List<BatchSubtitleItem> _, string _, string _, List<string>? preContext, List<string>? postContext, CancellationToken _) =>
            {
                capturedPreContext = preContext;
                capturedPostContext = postContext;
            })
            .ReturnsAsync(new Dictionary<int, string>
            {
                [1] = "unexpected context result",
                [2] = "repaired",
                [3] = "unexpected context result"
            });

        var contextualItem = new ContextualBatchSubtitleItem(
            new BatchSubtitleItem { Position = 2, Line = "Failed source" },
            ["Before"],
            ["After"]);
        var service = new BatchFallbackService(_loggerMock.Object);

        var result = await service.TranslateWithFallbackAsync(
            [contextualItem],
            batchServiceMock.Object,
            sourceLanguage: "en",
            targetLanguage: "pl",
            maxSplitAttempts: 3,
            fileIdentifier: "TestFile",
            batchNumber: 1,
            totalBatches: 1,
            cancellationToken: CancellationToken.None);

        Assert.Equal(new[] { "Before" }, capturedPreContext);
        Assert.Equal(new[] { "After" }, capturedPostContext);
        Assert.Single(result);
        Assert.Equal("repaired", result[2]);
        Assert.DoesNotContain(1, result.Keys);
        Assert.DoesNotContain(3, result.Keys);
    }

    [Fact]
    public async Task TranslateWithFallbackAsync_ContextualChunk_SendsContextFromTheChunkEdgesOnly()
    {
        var batchServiceMock = new Mock<IBatchTranslationService>();
        List<string>? capturedPreContext = null;
        List<string>? capturedPostContext = null;

        batchServiceMock
            .Setup(service => service.TranslateBatchAsync(
                It.IsAny<List<BatchSubtitleItem>>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((List<BatchSubtitleItem> chunk, string _, string _, List<string>? preContext, List<string>? postContext, CancellationToken _) =>
            {
                capturedPreContext = preContext;
                capturedPostContext = postContext;
                return chunk.ToDictionary(item => item.Position, item => $"T{item.Position}");
            });

        // Each line's own context reaches into its neighbours, as repair requests do.
        var chunk = new List<BatchSubtitleItem>
        {
            Contextual(10, ["L8", "L9"], ["L11", "L12"]),
            Contextual(11, ["L9", "L10"], ["L12", "L13"]),
            Contextual(12, ["L10", "L11"], ["L13", "L14"])
        };
        var service = new BatchFallbackService(_loggerMock.Object);

        await service.TranslateWithFallbackAsync(
            chunk,
            batchServiceMock.Object,
            sourceLanguage: "en",
            targetLanguage: "pl",
            maxSplitAttempts: 3,
            fileIdentifier: "TestFile",
            batchNumber: 1,
            totalBatches: 1,
            cancellationToken: CancellationToken.None);

        Assert.Equal(new[] { "L8", "L9" }, capturedPreContext);
        Assert.Equal(new[] { "L13", "L14" }, capturedPostContext);
    }

    [Fact]
    public async Task TranslateWithFallbackAsync_WhenAnItemStaysMissing_CarriesTheLinesTranslatedBeforeGivingUp()
    {
        var batch = Enumerable.Range(1, 4)
            .Select(position => new BatchSubtitleItem { Position = position, Line = $"Line {position}" })
            .ToList();
        var batchServiceMock = new Mock<IBatchTranslationService>();
        batchServiceMock
            .Setup(service => service.TranslateBatchAsync(
                It.IsAny<List<BatchSubtitleItem>>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((List<BatchSubtitleItem> chunk, string _, string _, List<string>? _, List<string>? _, CancellationToken _) =>
                chunk.ToDictionary(
                    item => item.Position,
                    item => item.Position == 4 ? string.Empty : $"T{item.Position}"));

        var service = new BatchFallbackService(_loggerMock.Object);

        var exception = await Assert.ThrowsAsync<BatchFallbackExhaustedException>(() => service.TranslateWithFallbackAsync(
            batch,
            batchServiceMock.Object,
            sourceLanguage: "en",
            targetLanguage: "pl",
            maxSplitAttempts: 3,
            fileIdentifier: "TestFile",
            batchNumber: 1,
            totalBatches: 1,
            cancellationToken: CancellationToken.None));

        Assert.Equal(
            new Dictionary<int, string> { [1] = "T1", [2] = "T2", [3] = "T3" },
            exception.TranslatedBeforeExhaustion);
    }

    private static ContextualBatchSubtitleItem Contextual(
        int position,
        List<string> preContext,
        List<string> postContext)
    {
        return new ContextualBatchSubtitleItem(
            new BatchSubtitleItem { Position = position, Line = $"L{position}" },
            preContext,
            postContext);
    }
}
