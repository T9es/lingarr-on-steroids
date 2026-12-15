using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Lingarr.Core.Entities;
using Lingarr.Core.Enum;
using Lingarr.Server.Interfaces.Services.Subtitle;
using Lingarr.Server.Models;
using Lingarr.Server.Models.FileSystem;
using Lingarr.Server.Tests.Services.Subtitle;
using Moq;
using Xunit;

namespace Lingarr.Server.Tests.Services.MediaSubtitleProcessor;

/// <summary>
/// A finished translation of a short-form episode has fewer entries than the fixed floor for
/// a "real" subtitle. The processor must judge it by the runtime, like the state check does,
/// or it queues a second translation over a complete one.
/// </summary>
public class ShortFormTargetTests : MediaSubtitleProcessorTestBase, IAsyncLifetime
{
    private const double FourAndAHalfMinutes = 270;

    private readonly string _directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        Directory.Delete(_directory, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task ProcessMediaForceAsync_WithCompleteShortFormTranslation_QueuesNothing()
    {
        var movie = await CreateShortFormMovieAsync(sourceEntries: 55, targetEntries: 48);
        var processor = CreateProcessor(DurationProviderReturning(FourAndAHalfMinutes));

        var queued = await processor.ProcessMediaForceAsync(
            movie,
            MediaType.Movie,
            forceProcess: false,
            forceTranslation: false);

        Assert.Equal(0, queued);
        TranslationRequestServiceMock.Verify(
            service => service.CreateRequest(It.IsAny<TranslateAbleSubtitle>(), It.IsAny<bool>()),
            Times.Never);
    }

    [Fact]
    public async Task ProcessMediaForceAsync_WithUnknownRuntime_StillQueuesTheSameShortTranslation()
    {
        var movie = await CreateShortFormMovieAsync(sourceEntries: 55, targetEntries: 48);
        var processor = CreateProcessor(DurationProviderReturning(null));

        var queued = await processor.ProcessMediaForceAsync(
            movie,
            MediaType.Movie,
            forceProcess: false,
            forceTranslation: false);

        Assert.Equal(1, queued);
    }

    [Fact]
    public async Task ProcessMediaForceAsync_WithAOneCueStubTarget_QueuesTheTranslationEvenForShortMedia()
    {
        var movie = await CreateShortFormMovieAsync(sourceEntries: 55, targetEntries: 1);
        var processor = CreateProcessor(DurationProviderReturning(FourAndAHalfMinutes));

        var queued = await processor.ProcessMediaForceAsync(
            movie,
            MediaType.Movie,
            forceProcess: false,
            forceTranslation: false);

        Assert.Equal(1, queued);
    }

    private static IMediaDurationProvider DurationProviderReturning(double? durationSeconds)
    {
        var provider = new Mock<IMediaDurationProvider>();
        provider
            .Setup(p => p.GetDurationSecondsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(durationSeconds);
        return provider.Object;
    }

    private async Task<Movie> CreateShortFormMovieAsync(int sourceEntries, int targetEntries)
    {
        SetupStandardSettings();
        File.WriteAllText(Path.Combine(_directory, "test.movie.mkv"), string.Empty);
        var sourcePath = Path.Combine(_directory, "test.movie.en.srt");
        var targetPath = Path.Combine(_directory, "test.movie.ro.srt");
        File.WriteAllText(sourcePath, TargetDialogueFloorTests.BuildSrt(sourceEntries));
        File.WriteAllText(targetPath, TargetDialogueFloorTests.BuildSrt(targetEntries));

        SubtitleServiceMock
            .Setup(service => service.GetAllSubtitles(It.IsAny<string>()))
            .ReturnsAsync(new List<Subtitles>
            {
                new()
                {
                    Path = sourcePath,
                    FileName = "test.movie.en.srt",
                    Language = "en",
                    Caption = "",
                    Format = ".srt"
                },
                new()
                {
                    Path = targetPath,
                    FileName = "test.movie.ro.srt",
                    Language = "ro",
                    Caption = "",
                    Format = ".srt"
                }
            });
        TranslationRequestServiceMock
            .Setup(service => service.CreateRequest(It.IsAny<TranslateAbleSubtitle>(), It.IsAny<bool>()))
            .ReturnsAsync(123);

        var movie = await CreateTestMovie();
        movie.Path = _directory;
        await DbContext.SaveChangesAsync();
        return movie;
    }
}
