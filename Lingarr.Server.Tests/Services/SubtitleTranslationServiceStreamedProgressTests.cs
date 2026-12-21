using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lingarr.Core.Entities;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Interfaces.Services.Translation;
using Lingarr.Server.Models.Batch;
using Lingarr.Server.Models.FileSystem;
using Lingarr.Server.Services;
using Lingarr.Server.Services.Translation;
using Lingarr.Server.Services.Translation.Streaming;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Lingarr.Server.Tests.Services;

/// <summary>
/// While a provider streams a batch, the request's progress follows the lines as they arrive instead of
/// waiting for the whole batch. These tests drive the real pipeline with a provider that reports lines
/// the way a streaming response does, and read what reached the progress service.
/// </summary>
public class SubtitleTranslationServiceStreamedProgressTests
{
    // Streamed updates are spaced just past the 250 ms window in which progress updates are dropped, so a
    // provider has to keep a stream open a little longer than that for an update to appear.
    private static readonly TimeSpan BeyondOneSpacing = TimeSpan.FromMilliseconds(380);

    [Fact]
    public async Task WhileABatchStreams_ProgressMovesBetweenBatchBoundaries_AndEndsOnTheBatchValue()
    {
        var emitted = new List<int>();
        var service = CreateService(emitted, async (items, call) =>
        {
            Stream(1);
            await Task.Delay(BeyondOneSpacing);
            Stream(2);
            await Task.Delay(BeyondOneSpacing);
            return Translations(items);
        });

        await service.TranslateSubtitlesBatch(
            Lines(4),
            Request(),
            stripSubtitleFormatting: false,
            batchSize: 4,
            batchRetryMode: "none",
            cancellationToken: CancellationToken.None);

        // 1 of 4 lines is 25% and 2 of 4 is 50%, both before the batch finishes at 100%.
        AssertInOrder(emitted, 25, 50, 100);
        AssertNeverMovesBack(emitted);
        Assert.Equal(100, emitted[^1]);
    }

    [Fact]
    public async Task AcrossBatches_StreamedProgressStaysBetweenTheNeighbouringBatchValues()
    {
        var emitted = new List<int>();
        var service = CreateService(emitted, async (items, call) =>
        {
            Stream(1);
            await Task.Delay(BeyondOneSpacing);
            return Translations(items);
        });

        await service.TranslateSubtitlesBatch(
            Lines(4),
            Request(),
            stripSubtitleFormatting: false,
            batchSize: 2,
            batchRetryMode: "none",
            cancellationToken: CancellationToken.None);

        // Batch one: half-received 25%, finished 50%. Batch two: half-received 75%, finished 100%.
        AssertInOrder(emitted, 25, 50, 75, 100);
        AssertNeverMovesBack(emitted);
    }

    [Fact]
    public async Task WhenAStreamRestarts_ProgressNeverMovesBackwards()
    {
        var emitted = new List<int>();
        var service = CreateService(emitted, async (items, call) =>
        {
            // A retry or split opens a new stream, which starts counting from one again.
            Stream(3);
            await Task.Delay(BeyondOneSpacing);
            Stream(1);
            await Task.Delay(BeyondOneSpacing);
            Stream(2);
            await Task.Delay(BeyondOneSpacing);
            return Translations(items);
        });

        await service.TranslateSubtitlesBatch(
            Lines(4),
            Request(),
            stripSubtitleFormatting: false,
            batchSize: 4,
            batchRetryMode: "none",
            cancellationToken: CancellationToken.None);

        Assert.Contains(75, emitted);
        Assert.DoesNotContain(25, emitted);
        Assert.DoesNotContain(50, emitted);
        AssertNeverMovesBack(emitted);
    }

    [Fact]
    public async Task WhenAProviderSendsMoreItemsThanAsked_StreamedProgressStopsBeforeFinished()
    {
        var emitted = new List<int>();
        var service = CreateService(emitted, async (items, call) =>
        {
            Stream(9);
            await Task.Delay(BeyondOneSpacing);
            return Translations(items);
        });

        await service.TranslateSubtitlesBatch(
            Lines(4),
            Request(),
            stripSubtitleFormatting: false,
            batchSize: 4,
            batchRetryMode: "none",
            cancellationToken: CancellationToken.None);

        // Nine of four items still reads as a complete batch, but never as a finished request.
        Assert.Contains(99, emitted);
        Assert.Equal(100, emitted[^1]);
        Assert.Equal(1, emitted.Count(percent => percent == 100));
    }

    [Fact]
    public async Task WithDeferredRepair_StreamedProgressUsesTheSameScaleAsTheBatchValue()
    {
        var emitted = new List<int>();
        var service = CreateService(emitted, async (items, call) =>
        {
            Stream(2);
            await Task.Delay(BeyondOneSpacing);
            return Translations(items);
        });

        await service.TranslateSubtitlesBatch(
            Lines(4),
            Request(),
            stripSubtitleFormatting: false,
            batchSize: 4,
            batchRetryMode: "deferred",
            cancellationToken: CancellationToken.None);

        // Half of four lines is 50% of the batches' share, which is 95% of the bar: 47%.
        AssertInOrder(emitted, 47, 95, 100);
        Assert.DoesNotContain(emitted, percent => percent > 95 && percent < 100);
    }

    [Fact]
    public async Task OnlyTheMainBatchCallListens_TheDeferredRepairCallDoesNot()
    {
        var emitted = new List<int>();
        var listeningByCall = new List<bool>();
        var service = CreateService(
            emitted,
            (items, call) =>
            {
                lock (listeningByCall) listeningByCall.Add(StreamingProgress.Current != null);
                Stream(1);

                // The first call leaves line two untranslated, which sends it to the repair pass.
                return Task.FromResult(call == 1
                    ? Translations(items.Where(item => item.Position != 2).ToList())
                    : Translations(items));
            },
            deferredRepair: true);

        await service.TranslateSubtitlesBatch(
            Lines(2),
            Request(),
            stripSubtitleFormatting: false,
            batchSize: 2,
            batchRetryMode: "deferred",
            cancellationToken: CancellationToken.None);

        Assert.True(listeningByCall.Count >= 2, $"Expected a main call and a repair call, saw {listeningByCall.Count}.");
        Assert.True(listeningByCall[0], "The main batch call was not listening for streamed lines.");
        Assert.All(listeningByCall.Skip(1), listening => Assert.False(listening, "A repair call was listening."));
    }

    [Fact]
    public async Task WhenTheProviderNeverStreams_ProgressIsUnchanged()
    {
        var emitted = new List<int>();
        var service = CreateService(emitted, (items, call) => Task.FromResult(Translations(items)));

        await service.TranslateSubtitlesBatch(
            Lines(4),
            Request(),
            stripSubtitleFormatting: false,
            batchSize: 2,
            batchRetryMode: "none",
            cancellationToken: CancellationToken.None);

        Assert.DoesNotContain(emitted, percent => percent is not (0 or 50 or 100));
        Assert.Equal(100, emitted[^1]);
    }

    [Fact]
    public async Task WhenABatchFails_NoStreamedUpdateLeaksOutAfterwards()
    {
        var emitted = new List<int>();
        var service = CreateService(emitted, async (items, call) =>
        {
            Stream(2);
            await Task.Delay(BeyondOneSpacing);
            throw new Lingarr.Server.Exceptions.TranslationException("API key not valid. Please pass a valid API key.");
        });

        await Assert.ThrowsAsync<Lingarr.Server.Exceptions.TranslationException>(() => service.TranslateSubtitlesBatch(
            Lines(4),
            Request(),
            stripSubtitleFormatting: false,
            batchSize: 4,
            batchRetryMode: "none",
            cancellationToken: CancellationToken.None));

        var countWhenItFailed = emitted.Count;
        await Task.Delay(BeyondOneSpacing * 2);

        Assert.Equal(countWhenItFailed, emitted.Count);
        Assert.Null(StreamingProgress.Current);
    }

    private static void Stream(int linesReceived) => StreamingProgress.Current?.Report(linesReceived);

    private static SubtitleTranslationService CreateService(
        List<int> emitted,
        Func<List<BatchSubtitleItem>, int, Task<Dictionary<int, string>>> provider,
        bool deferredRepair = false)
    {
        var translationServiceMock = new Mock<ITranslationService>();
        var batchServiceMock = translationServiceMock.As<IBatchTranslationService>();
        var progressServiceMock = new Mock<IProgressService>();
        var calls = 0;

        progressServiceMock
            .Setup(service => service.Emit(It.IsAny<TranslationRequest>(), It.IsAny<int>()))
            .Callback((TranslationRequest _, int progress) =>
            {
                lock (emitted) emitted.Add(progress);
            })
            .Returns(Task.CompletedTask);

        batchServiceMock
            .Setup(service => service.TranslateBatchAsync(
                It.IsAny<List<BatchSubtitleItem>>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .Returns((List<BatchSubtitleItem> items, string _, string _, List<string>? _, List<string>? _, CancellationToken _) =>
                provider(items, Interlocked.Increment(ref calls)));

        return new SubtitleTranslationService(
            translationServiceMock.Object,
            new Mock<ILogger>().Object,
            progressServiceMock.Object,
            new BatchFallbackService(NullLogger<BatchFallbackService>.Instance),
            new DeferredRepairService(NullLogger<DeferredRepairService>.Instance));
    }

    private static Dictionary<int, string> Translations(List<BatchSubtitleItem> items) =>
        items.ToDictionary(item => item.Position, item => $"To jest przetłumaczona linia numer {item.Position}");

    private static List<SubtitleItem> Lines(int count) =>
        Enumerable.Range(1, count)
            .Select(position => new SubtitleItem
            {
                Position = position,
                Lines = [$"Where is the key number {position}?"],
                PlaintextLines = [$"Where is the key number {position}?"]
            })
            .ToList();

    private static TranslationRequest Request() => new()
    {
        Id = 4242,
        Title = "Episode",
        SourceLanguage = "en",
        TargetLanguage = "pl",
        MediaType = Lingarr.Core.Enum.MediaType.Show,
        Status = Lingarr.Core.Enum.TranslationStatus.InProgress
    };

    private static void AssertInOrder(List<int> emitted, params int[] expected)
    {
        var position = 0;
        foreach (var percent in emitted.ToList())
        {
            if (position < expected.Length && percent == expected[position])
            {
                position++;
            }
        }

        Assert.True(
            position == expected.Length,
            $"Expected {string.Join(", ", expected)} in that order, but progress was: {string.Join(", ", emitted)}.");
    }

    private static void AssertNeverMovesBack(List<int> emitted)
    {
        for (var index = 1; index < emitted.Count; index++)
        {
            Assert.True(
                emitted[index] >= emitted[index - 1],
                $"Progress went from {emitted[index - 1]} to {emitted[index]}: {string.Join(", ", emitted)}.");
        }
    }
}
