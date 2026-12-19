using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lingarr.Core.Entities;
using Lingarr.Core.Enum;
using Lingarr.Server.Exceptions;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Interfaces.Services.Translation;
using Lingarr.Server.Models.Batch;
using Lingarr.Server.Models.FileSystem;
using Lingarr.Server.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Lingarr.Server.Tests.Services;

/// <summary>Lines whose translation mixes Latin and Cyrillic letters inside a word.</summary>
public class SubtitleTranslationServiceMixedAlphabetTests
{
    private const string Mixed = "Dziекuję za pomoc.";
    private const string Clean = "Dziękuję za pomoc.";

    private readonly Mock<ITranslationService> _provider = new();
    private readonly Mock<IBatchTranslationService> _batchProvider;

    public SubtitleTranslationServiceMixedAlphabetTests()
    {
        _batchProvider = _provider.As<IBatchTranslationService>();
    }

    [Fact]
    public async Task Batch_TranslatesOnlyTheMixedLineAgain()
    {
        SetupBatches(retryAnswer: Clean);

        var result = await TranslateBatchAsync();

        Assert.Equal([Clean, "Do widzenia."], result);
        _batchProvider.Verify(provider => provider.TranslateBatchAsync(
            It.Is<List<BatchSubtitleItem>>(batch => batch.Count == 1 && batch[0].Position == 1),
            "en", "pl", null, null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(Mixed)]
    [InlineData("")]
    [InlineData(null)] // the provider fails
    public async Task Batch_KeepsTheFirstTranslationWhenTheRetryIsNoBetter(string? retryAnswer)
    {
        SetupBatches(retryAnswer);

        Assert.Equal([Mixed, "Do widzenia."], await TranslateBatchAsync());
    }

    [Fact]
    public async Task SingleLine_TranslatesTheMixedLineAgain()
    {
        var provider = new Mock<ITranslationService>();
        provider
            .SetupSequence(service => service.TranslateAsync(
                It.IsAny<string>(), "en", "pl", It.IsAny<List<string>?>(), It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mixed)
            .ReturnsAsync(Clean);
        var service = new SubtitleTranslationService(
            provider.Object, NullLogger.Instance, Mock.Of<IProgressService>());

        var result = await service.TranslateSubtitles(
            [Cue(1, "Thank you for helping.")], Request(), false, 0, 0, false, CancellationToken.None);

        Assert.Equal([Clean], result.Select(cue => cue.TranslatedLines!.Single()));
    }

    private void SetupBatches(string? retryAnswer)
    {
        _batchProvider
            .Setup(provider => provider.TranslateBatchAsync(
                It.IsAny<List<BatchSubtitleItem>>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<List<string>?>(), It.IsAny<List<string>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((List<BatchSubtitleItem> batch, string _, string _, List<string>? _, List<string>? _,
                CancellationToken _) => batch.Count == 2
                ? new Dictionary<int, string> { [1] = Mixed, [2] = "Do widzenia." }
                : new Dictionary<int, string>
                {
                    [1] = retryAnswer ?? throw new TranslationException("The provider is down.")
                });
    }

    private async Task<IEnumerable<string>> TranslateBatchAsync()
    {
        var service = new SubtitleTranslationService(
            _provider.Object, NullLogger.Instance, Mock.Of<IProgressService>());
        var result = await service.TranslateSubtitlesBatch(
            [Cue(1, "Thank you for helping."), Cue(2, "Goodbye now.")], Request(), stripSubtitleFormatting: false);
        return result.Select(cue => cue.TranslatedLines!.Single());
    }

    private static SubtitleItem Cue(int position, string text) => new()
    {
        Position = position,
        StartTime = position * 1_000,
        EndTime = position * 1_000 + 900,
        Lines = [text],
        PlaintextLines = [text]
    };

    private static TranslationRequest Request() => new()
    {
        Title = "Example",
        SourceLanguage = "en",
        TargetLanguage = "pl",
        MediaType = MediaType.Movie,
        Status = TranslationStatus.InProgress
    };
}
