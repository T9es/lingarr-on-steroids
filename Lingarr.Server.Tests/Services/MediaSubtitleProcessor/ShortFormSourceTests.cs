using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Lingarr.Core.Configuration;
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
/// Once an embedded track has been extracted its entry count is known, and a short-form
/// episode's track is below the fixed 50 entry check. The processor must judge it by the
/// runtime, or a short episode that needs another translation can never get one. Every case runs
/// in both source modes: automatic mode, which the live instance uses, takes a different
/// selection path than a configured source language.
/// </summary>
public class ShortFormSourceTests : MediaSubtitleProcessorTestBase, IAsyncLifetime
{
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProcessMediaForceAsync_WithExtractedShortFormSource_QueuesTheTranslation(bool autoMode)
    {
        var movie = await CreateMovieWithExtractedSourceAsync(autoMode, extractedEntries: 46);
        var processor = CreateProcessor(DurationProviderReturning(210));

        var queued = await processor.ProcessMediaForceAsync(
            movie,
            MediaType.Movie,
            forceProcess: true,
            forceTranslation: false);

        Assert.Equal(1, queued);
        TranslationRequestServiceMock.Verify(
            service => service.CreateRequest(
                It.Is<TranslateAbleSubtitle>(request =>
                    request.SourceLanguage == "en" && request.TargetLanguage == "pl"),
                It.IsAny<bool>()),
            Times.Once);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProcessMediaForceAsync_WithUnknownRuntime_StillRejectsTheSparseExtractedSource(bool autoMode)
    {
        var movie = await CreateMovieWithExtractedSourceAsync(autoMode, extractedEntries: 46);
        var processor = CreateProcessor(DurationProviderReturning(null));

        var queued = await processor.ProcessMediaForceAsync(
            movie,
            MediaType.Movie,
            forceProcess: true,
            forceTranslation: false);

        Assert.Equal(0, queued);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProcessMediaForceAsync_WithTinyExtractedTrack_RejectsItEvenForShortMedia(bool autoMode)
    {
        var movie = await CreateMovieWithExtractedSourceAsync(autoMode, extractedEntries: 3);
        var processor = CreateProcessor(DurationProviderReturning(210));

        var queued = await processor.ProcessMediaForceAsync(
            movie,
            MediaType.Movie,
            forceProcess: true,
            forceTranslation: false);

        Assert.Equal(0, queued);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProcessMediaForceAsync_ForLongMediaWithASignsTrack_KeepsTheFixedCheck(bool autoMode)
    {
        // A 25 minute episode with a sparse signs track beside its 55 entry dialogue track. The signs
        // track makes the processor look up the runtime, and the runtime-aware check for 25 minutes is
        // 63, which would reject the dialogue track that the fixed check of 50 accepts today.
        var movie = await CreateMovieWithExtractedSourceAsync(
            autoMode,
            extractedEntries: 55,
            signsTrackEntries: 10);
        var processor = CreateProcessor(DurationProviderReturning(1500));

        var queued = await processor.ProcessMediaForceAsync(
            movie,
            MediaType.Movie,
            forceProcess: true,
            forceTranslation: false);

        Assert.Equal(1, queued);
    }

    [Theory]
    [InlineData(210.0, 1)]
    [InlineData(null, 0)]
    public async Task ProcessMedia_ValidatesAnExistingTranslationAgainstAnExtractedShortFormSource(
        double? runtimeSeconds,
        int expectedExtractions)
    {
        // The scan path re-extracts the embedded source to check an existing translation. It can
        // only do that when it accepts the short source.
        var movie = await CreateMovieWithExtractedSourceAsync(autoMode: false, extractedEntries: 46);
        var existingTranslation = new Subtitles
        {
            FileName = "short.movie.pl.srt",
            Path = Path.Combine(_directory, "short.movie.pl.srt"),
            Language = "pl",
            Format = "srt"
        };
        File.WriteAllText(existingTranslation.Path, TargetDialogueFloorTests.BuildSrt(46));
        SubtitleServiceMock
            .Setup(service => service.GetAllSubtitles(It.IsAny<string>()))
            .ReturnsAsync(new List<Subtitles> { existingTranslation });
        SettingServiceMock
            .Setup(service => service.GetSetting(SettingKeys.SubtitleValidation.IntegrityValidationEnabled))
            .ReturnsAsync("true");
        SubtitleExtractionServiceMock
            .Setup(service => service.ExtractSubtitle(It.IsAny<string>(), 1, It.IsAny<string>(), "srt", "en"))
            .ReturnsAsync(Path.Combine(_directory, "temp-source.srt"));
        var processor = CreateProcessor(DurationProviderReturning(runtimeSeconds));

        await processor.ProcessMedia(movie, MediaType.Movie);

        SubtitleExtractionServiceMock.Verify(
            service => service.ExtractSubtitle(It.IsAny<string>(), 1, It.IsAny<string>(), "srt", "en"),
            Times.Exactly(expectedExtractions));
    }

    private static IMediaDurationProvider DurationProviderReturning(double? durationSeconds)
    {
        var provider = new Mock<IMediaDurationProvider>();
        provider
            .Setup(p => p.GetDurationSecondsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(durationSeconds);
        return provider.Object;
    }

    private async Task<Movie> CreateMovieWithExtractedSourceAsync(
        bool autoMode,
        int extractedEntries,
        int? signsTrackEntries = null)
    {
        SettingServiceMock
            .Setup(service => service.GetSettingAsJson<SourceLanguage>(SettingKeys.Translation.SourceLanguages))
            .ReturnsAsync(autoMode
                ? new List<SourceLanguage>()
                : new List<SourceLanguage> { new() { Code = "en", Name = "English" } });
        SettingServiceMock
            .Setup(service => service.GetSettingAsJson<TargetLanguage>(SettingKeys.Translation.TargetLanguages))
            .ReturnsAsync(new List<TargetLanguage> { new() { Code = "pl", Name = "Polish" } });
        SettingServiceMock
            .Setup(service => service.GetSetting(SettingKeys.Translation.SourceLanguageMode))
            .ReturnsAsync(autoMode ? "auto" : "manual");
        SettingServiceMock
            .Setup(service => service.GetSetting(SettingKeys.Translation.IgnoreCaptions))
            .ReturnsAsync("true");
        SettingServiceMock
            .Setup(service => service.GetSetting(SettingKeys.Translation.SubtitleOutputMode))
            .ReturnsAsync("srt-only");

        File.WriteAllText(Path.Combine(_directory, "short.movie.mkv"), string.Empty);

        // No sidecar subtitles: the English source only exists as an extracted embedded track.
        SubtitleServiceMock
            .Setup(service => service.GetAllSubtitles(It.IsAny<string>()))
            .ReturnsAsync(new List<Subtitles>());
        TranslationRequestServiceMock
            .Setup(service => service.CreateRequest(It.IsAny<TranslateAbleSubtitle>(), It.IsAny<bool>()))
            .ReturnsAsync(123);

        var movie = await CreateTestMovie("short.movie.mkv");
        movie.Path = _directory;
        await DbContext.EmbeddedSubtitles.AddAsync(
            ExtractedEnglishTrack(movie.Id, streamIndex: 1, title: "English", extractedEntries));
        if (signsTrackEntries.HasValue)
        {
            await DbContext.EmbeddedSubtitles.AddAsync(
                ExtractedEnglishTrack(movie.Id, streamIndex: 2, title: "Signs & Songs", signsTrackEntries.Value));
        }

        await DbContext.SaveChangesAsync();
        return movie;
    }

    private EmbeddedSubtitle ExtractedEnglishTrack(int movieId, int streamIndex, string title, int entries)
    {
        var extractedPath = Path.Combine(_directory, $"short.movie.stream{streamIndex}.en.srt");
        File.WriteAllText(extractedPath, TargetDialogueFloorTests.BuildSrt(entries));
        return new EmbeddedSubtitle
        {
            MovieId = movieId,
            StreamIndex = streamIndex,
            Language = "eng",
            CodecName = "subrip",
            IsTextBased = true,
            Title = title,
            IsExtracted = true,
            ExtractedPath = extractedPath
        };
    }
}
