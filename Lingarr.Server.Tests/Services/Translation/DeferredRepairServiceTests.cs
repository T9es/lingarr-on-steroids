using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lingarr.Core.Entities;
using Lingarr.Server.Exceptions;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Interfaces.Services.Translation;
using Lingarr.Server.Models.Batch;
using Lingarr.Server.Models.FileSystem;
using Lingarr.Server.Services.Subtitle;
using Lingarr.Server.Services.Translation;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace Lingarr.Server.Tests.Services.Translation;

public class DeferredRepairServiceTests
{
    [Fact]
    public void BuildContextualRepairBatch_UsesProviderVisibleTextAndPreservesVisibleNewlines()
    {
        var service = new DeferredRepairService(Mock.Of<ILogger<DeferredRepairService>>());
        var subtitles = new List<SubtitleItem>
        {
            new()
            {
                Position = 1,
                Lines = ["{\\an8}Line one\\NLine two"],
                PlaintextLines = ["Line one Line two"],
                SsaFormat = new SsaFormat { WrapStyle = SsaWrapStyle.None },
                SsaDialogue = new SsaDialogue { Style = "Signs" }
            },
            new()
            {
                Position = 2,
                Lines = ["<i>Context</i>"],
                PlaintextLines = ["Context"]
            }
        };

        var providerTextByPosition = new Dictionary<int, string>
        {
            [1] = BuildAssProviderVisibleText("{\\an8}Line one\\NLine two"),
            [2] = BuildInlineProviderVisibleText("<i>Context</i>")
        };

        var batch = service.BuildContextualRepairBatch(
            [new RepairItem { Position = 1, OriginalLine = providerTextByPosition[1], OriginalBatchIndex = 1 }],
            subtitles,
            contextRadius: 1,
            providerTextByPosition);

        var failedItem = Assert.Single(batch.Items, item => item.Position == 1);
        Assert.Equal("Line one\nLine two", failedItem.Line);
        Assert.DoesNotContain("{", failedItem.Line, StringComparison.Ordinal);

        var contextItem = Assert.Single(batch.Items, item => item.Position == 2);
        Assert.Equal("Context", contextItem.Line);
        Assert.DoesNotContain("<", contextItem.Line, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildContextualRepairBatch_WhenProviderVisibleTextMissing_FallsBackToPlaintextWithNewlines()
    {
        var service = new DeferredRepairService(Mock.Of<ILogger<DeferredRepairService>>());
        var subtitles = new List<SubtitleItem>
        {
            new()
            {
                Position = 10,
                Lines = ["{\\an8}First", "Second"],
                PlaintextLines = ["First", "Second"],
                SsaFormat = new SsaFormat { WrapStyle = SsaWrapStyle.None },
                SsaDialogue = new SsaDialogue { Style = "Signs" }
            }
        };

        var batch = service.BuildContextualRepairBatch(
            [new RepairItem { Position = 10, OriginalLine = "First\nSecond", OriginalBatchIndex = 1 }],
            subtitles,
            contextRadius: 0,
            providerVisibleTextByPosition: new Dictionary<int, string>());

        var failedItem = Assert.Single(batch.Items);
        Assert.Equal("First\nSecond", failedItem.Line);
    }

    [Fact]
    public async Task ExecuteRepairAsync_SendsOnlyFailedRepresentativesWithContext_AndIgnoresExtraResults()
    {
        var fallbackServiceMock = new Mock<IBatchFallbackService>();
        List<BatchSubtitleItem>? capturedBatch = null;

        fallbackServiceMock
            .Setup(service => service.TranslateWithFallbackAsync(
                It.IsAny<List<BatchSubtitleItem>>(),
                It.IsAny<IBatchTranslationService>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<int>(),
                It.IsAny<CancellationToken>()))
            .Callback((List<BatchSubtitleItem> batch, IBatchTranslationService _, string _, string _, int _, string _, int _, int _, CancellationToken _) =>
            {
                capturedBatch = batch;
            })
            .ReturnsAsync(new Dictionary<int, string>
            {
                [1] = "context must not be applied",
                [2] = "repaired",
                [3] = "context must not be applied"
            });

        var repairBatch = new ContextualRepairBatch
        {
            Items =
            [
                new BatchSubtitleItem { Position = 1, Line = "Before" },
                new BatchSubtitleItem { Position = 2, Line = "Failed source" },
                new BatchSubtitleItem { Position = 3, Line = "After" }
            ],
            FailedPositions = [2],
            Ranges = [new ContextRange(1, 3)],
            ContextRadius = 1
        };

        var service = new DeferredRepairService(Mock.Of<ILogger<DeferredRepairService>>());
        var result = new Dictionary<int, string>();
        await service.ExecuteRepairAsync(
            repairBatch,
            Mock.Of<IBatchTranslationService>(),
            fallbackServiceMock.Object,
            "en",
            "pl",
            batchSize: 10,
            maxRetries: 1,
            fileIdentifier: "test",
            result,
            CancellationToken.None);

        var request = Assert.Single(capturedBatch!);
        var contextualRequest = Assert.IsType<ContextualBatchSubtitleItem>(request);
        Assert.Equal(2, contextualRequest.Position);
        Assert.Equal(new[] { "Before" }, contextualRequest.PreContext);
        Assert.Equal(new[] { "After" }, contextualRequest.PostContext);
        Assert.Single(result);
        Assert.Equal("repaired", result[2]);
        Assert.DoesNotContain(1, result.Keys);
        Assert.DoesNotContain(3, result.Keys);
    }

    [Fact]
    public async Task ExecuteRepairAsync_BatchesMultipleFailedItemsPerApiCall()
    {
        var fallbackServiceMock = new Mock<IBatchFallbackService>();
        var calls = new List<List<BatchSubtitleItem>>();

        fallbackServiceMock
            .Setup(service => service.TranslateWithFallbackAsync(
                It.IsAny<List<BatchSubtitleItem>>(),
                It.IsAny<IBatchTranslationService>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<int>(),
                It.IsAny<CancellationToken>()))
            .Callback((List<BatchSubtitleItem> batch, IBatchTranslationService _, string _, string _, int _, string _, int _, int _, CancellationToken _) =>
            {
                calls.Add(batch);
            })
            .Returns((List<BatchSubtitleItem> batch, IBatchTranslationService _, string _, string _, int _, string _, int _, int _, CancellationToken _) =>
                Task.FromResult(batch.ToDictionary(item => item.Position, item => $"t{item.Position}")));

        var positions = Enumerable.Range(1, 250).ToList();
        var repairBatch = new ContextualRepairBatch
        {
            Items = positions.Select(position => new BatchSubtitleItem { Position = position, Line = $"L{position}" }).ToList(),
            FailedPositions = positions.ToHashSet(),
            Ranges = [new ContextRange(1, 250)]
        };

        var service = new DeferredRepairService(Mock.Of<ILogger<DeferredRepairService>>());
        var result = new Dictionary<int, string>();
        await service.ExecuteRepairAsync(
            repairBatch,
            Mock.Of<IBatchTranslationService>(),
            fallbackServiceMock.Object,
            "en",
            "pl",
            batchSize: 100,
            maxRetries: 1,
            fileIdentifier: "test",
            result,
            CancellationToken.None);

        // 250 failed items split into 100/100/50 -> exactly 3 API calls, not 250
        Assert.Equal(3, calls.Count);
        Assert.Equal([100, 100, 50], calls.Select(call => call.Count).ToArray());
        Assert.Equal(250, result.Count);
    }

    [Fact]
    public async Task ExecuteRepairAsync_WhenRetriesAreExhausted_ReturnsMissingTranslationData()
    {
        var fallbackServiceMock = new Mock<IBatchFallbackService>();
        fallbackServiceMock
            .Setup(service => service.TranslateWithFallbackAsync(
                It.IsAny<List<BatchSubtitleItem>>(),
                It.IsAny<IBatchTranslationService>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<int>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<int, string>());

        var repairBatch = new ContextualRepairBatch
        {
            Items =
            [
                new BatchSubtitleItem { Position = 8, Line = "Failed source" }
            ],
            FailedPositions = [8],
            Ranges = [new ContextRange(8, 8)]
        };

        var exception = await Assert.ThrowsAsync<MissingTranslationException>(() =>
            new DeferredRepairService(Mock.Of<ILogger<DeferredRepairService>>()).ExecuteRepairAsync(
                repairBatch,
                Mock.Of<IBatchTranslationService>(),
                fallbackServiceMock.Object,
                "en",
                "pl",
                batchSize: 1,
                maxRetries: 0,
                fileIdentifier: "test",
                new Dictionary<int, string>(),
                CancellationToken.None));

        var missingCue = Assert.Single(exception.MissingCues);
        Assert.Equal(8, missingCue.Position);
        Assert.Equal("Failed source", missingCue.SourceText);
    }

    [Fact]
    public async Task ExecuteRepairAsync_ForNeighbouringFailedLines_SendsContextThatNeverRepeatsTheLinesBeingRepaired()
    {
        var subtitles = NumberedSubtitles(30);
        var providerTextByPosition = subtitles.ToDictionary(item => item.Position, item => item.PlaintextLines[0]);
        var failedItems = Enumerable.Range(10, 11)
            .Select(position => new RepairItem
            {
                Position = position,
                OriginalLine = $"Line {position}",
                OriginalBatchIndex = 1
            })
            .ToList();

        var providerCalls = new List<(List<BatchSubtitleItem> Items, List<string>? PreContext, List<string>? PostContext)>();
        var batchServiceMock = new Mock<IBatchTranslationService>();
        batchServiceMock
            .Setup(service => service.TranslateBatchAsync(
                It.IsAny<List<BatchSubtitleItem>>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((List<BatchSubtitleItem> items, string _, string _, List<string>? preContext, List<string>? postContext, CancellationToken _) =>
            {
                providerCalls.Add((items, preContext, postContext));
                return items.ToDictionary(item => item.Position, item => $"Linia {item.Position}");
            });

        var service = new DeferredRepairService(Mock.Of<ILogger<DeferredRepairService>>());
        var repairBatch = service.BuildContextualRepairBatch(
            failedItems,
            subtitles,
            contextRadius: 5,
            providerTextByPosition);
        var repaired = new Dictionary<int, string>();

        await service.ExecuteRepairAsync(
            repairBatch,
            batchServiceMock.Object,
            new BatchFallbackService(Mock.Of<ILogger<BatchFallbackService>>()),
            "en",
            "pl",
            batchSize: 50,
            maxRetries: 1,
            fileIdentifier: "test",
            repaired,
            CancellationToken.None);

        var call = Assert.Single(providerCalls);
        Assert.Equal(Enumerable.Range(10, 11), call.Items.Select(item => item.Position));
        Assert.Equal(Enumerable.Range(5, 5).Select(position => $"Line {position}"), call.PreContext);
        Assert.Equal(Enumerable.Range(21, 5).Select(position => $"Line {position}"), call.PostContext);
        var linesBeingRepaired = call.Items.Select(item => item.Line).ToHashSet();
        Assert.DoesNotContain(call.PreContext!, linesBeingRepaired.Contains);
        Assert.DoesNotContain(call.PostContext!, linesBeingRepaired.Contains);
        Assert.Equal(11, repaired.Count);
    }

    [Fact]
    public async Task ExecuteRepairAsync_CapsEachLinesContextAtTheRadiusEvenWhenRangesMerge()
    {
        var subtitles = NumberedSubtitles(30);
        var providerTextByPosition = subtitles.ToDictionary(item => item.Position, item => item.PlaintextLines[0]);
        List<BatchSubtitleItem>? capturedChunk = null;
        var fallbackServiceMock = new Mock<IBatchFallbackService>();
        fallbackServiceMock
            .Setup(service => service.TranslateWithFallbackAsync(
                It.IsAny<List<BatchSubtitleItem>>(),
                It.IsAny<IBatchTranslationService>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<int>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((List<BatchSubtitleItem> chunk, IBatchTranslationService _, string _, string _, int _, string _, int _, int _, CancellationToken _) =>
            {
                capturedChunk = chunk;
                return chunk.ToDictionary(item => item.Position, item => $"Linia {item.Position}");
            });

        var service = new DeferredRepairService(Mock.Of<ILogger<DeferredRepairService>>());
        // Radius 2 around positions 10 and 14 merges into one range, 8..16.
        var repairBatch = service.BuildContextualRepairBatch(
            [
                new RepairItem { Position = 10, OriginalLine = "Line 10", OriginalBatchIndex = 1 },
                new RepairItem { Position = 14, OriginalLine = "Line 14", OriginalBatchIndex = 1 }
            ],
            subtitles,
            contextRadius: 2,
            providerTextByPosition);

        await service.ExecuteRepairAsync(
            repairBatch,
            Mock.Of<IBatchTranslationService>(),
            fallbackServiceMock.Object,
            "en",
            "pl",
            batchSize: 10,
            maxRetries: 1,
            fileIdentifier: "test",
            new Dictionary<int, string>(),
            CancellationToken.None);

        var requests = capturedChunk!.Cast<ContextualBatchSubtitleItem>().ToList();
        Assert.Equal([10, 14], requests.Select(request => request.Position));
        Assert.Equal(new[] { "Line 8", "Line 9" }, requests[0].PreContext);
        Assert.Equal(new[] { "Line 11", "Line 12" }, requests[0].PostContext);
        Assert.Equal(new[] { "Line 12", "Line 13" }, requests[1].PreContext);
        Assert.Equal(new[] { "Line 15", "Line 16" }, requests[1].PostContext);
    }

    [Fact]
    public async Task ExecuteRepairAsync_WhenALaterChunkPauses_KeepsLinesRepairedByEarlierChunks()
    {
        var fallbackServiceMock = new Mock<IBatchFallbackService>();
        fallbackServiceMock
            .Setup(service => service.TranslateWithFallbackAsync(
                It.Is<List<BatchSubtitleItem>>(chunk => chunk[0].Position == 1),
                It.IsAny<IBatchTranslationService>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<int>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<int, string> { [1] = "t1", [2] = "t2" });
        fallbackServiceMock
            .Setup(service => service.TranslateWithFallbackAsync(
                It.Is<List<BatchSubtitleItem>>(chunk => chunk[0].Position == 3),
                It.IsAny<IBatchTranslationService>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<int>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ProviderPauseException("Gemini", "Quota exhausted", DateTime.UtcNow.AddHours(1)));

        var repairBatch = new ContextualRepairBatch
        {
            Items = Enumerable.Range(1, 4)
                .Select(position => new BatchSubtitleItem { Position = position, Line = $"Failed {position}" })
                .ToList(),
            FailedPositions = [1, 2, 3, 4]
        };
        var repaired = new Dictionary<int, string>();

        await Assert.ThrowsAsync<ProviderPauseException>(() =>
            new DeferredRepairService(Mock.Of<ILogger<DeferredRepairService>>()).ExecuteRepairAsync(
                repairBatch,
                Mock.Of<IBatchTranslationService>(),
                fallbackServiceMock.Object,
                "en",
                "pl",
                batchSize: 2,
                maxRetries: 1,
                fileIdentifier: "test",
                repaired,
                CancellationToken.None));

        Assert.Equal(new Dictionary<int, string> { [1] = "t1", [2] = "t2" }, repaired);
    }

    [Fact]
    public async Task ExecuteRepairAsync_WhenTheSplitterGivesUp_KeepsTheLinesItTranslatedAndRetriesOnlyTheRest()
    {
        var requestedChunks = new List<int[]>();
        var fallbackServiceMock = new Mock<IBatchFallbackService>();
        fallbackServiceMock
            .Setup(service => service.TranslateWithFallbackAsync(
                It.IsAny<List<BatchSubtitleItem>>(),
                It.IsAny<IBatchTranslationService>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<int>(),
                It.IsAny<CancellationToken>()))
            .Returns((List<BatchSubtitleItem> chunk, IBatchTranslationService _, string _, string _, int _, string _, int _, int _, CancellationToken _) =>
            {
                requestedChunks.Add(chunk.Select(item => item.Position).ToArray());
                var translatedBeforeGivingUp = chunk
                    .Where(item => item.Position != 3)
                    .ToDictionary(item => item.Position, item => $"t{item.Position}");
                return Task.FromException<Dictionary<int, string>>(new BatchFallbackExhaustedException(
                    "Translation failed after 3 fallback attempts. 1 items could not be translated.",
                    translatedBeforeGivingUp));
            });

        var repairBatch = new ContextualRepairBatch
        {
            Items = Enumerable.Range(1, 3)
                .Select(position => new BatchSubtitleItem { Position = position, Line = $"Failed {position}" })
                .ToList(),
            FailedPositions = [1, 2, 3]
        };
        var repaired = new Dictionary<int, string>();

        var exception = await Assert.ThrowsAsync<MissingTranslationException>(() =>
            new DeferredRepairService(Mock.Of<ILogger<DeferredRepairService>>()).ExecuteRepairAsync(
                repairBatch,
                Mock.Of<IBatchTranslationService>(),
                fallbackServiceMock.Object,
                "en",
                "pl",
                batchSize: 10,
                maxRetries: 1,
                fileIdentifier: "test",
                repaired,
                CancellationToken.None));

        Assert.Equal(new Dictionary<int, string> { [1] = "t1", [2] = "t2" }, repaired);
        Assert.Equal([3], exception.MissingCues.Select(cue => cue.Position));
        Assert.Equal(2, requestedChunks.Count);
        Assert.Equal([1, 2, 3], requestedChunks[0]);
        Assert.Equal([3], requestedChunks[1]);
    }

    private static List<SubtitleItem> NumberedSubtitles(int count)
    {
        return Enumerable.Range(1, count)
            .Select(position => new SubtitleItem
            {
                Position = position,
                Lines = [$"Line {position}"],
                PlaintextLines = [$"Line {position}"]
            })
            .ToList();
    }

    private static string BuildAssProviderVisibleText(string line)
    {
        var structure = new SubtitleTextStructure(
            SubtitleStructureMode.Ass,
            [line],
            new AssTextStructureParser().Parse([line]));
        return structure.ProviderVisibleText;
    }

    private static string BuildInlineProviderVisibleText(string line)
    {
        var structure = new SubtitleTextStructure(
            SubtitleStructureMode.InlineMarkup,
            [line],
            new InlineMarkupStructureParser().Parse([line]));
        return structure.ProviderVisibleText;
    }
}
