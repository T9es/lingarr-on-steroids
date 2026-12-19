using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Lingarr.Core.Configuration;
using Lingarr.Core.Data;
using Lingarr.Core.Entities;
using Lingarr.Core.Enum;
using Lingarr.Server.Exceptions;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Interfaces.Services.Subtitle;
using Lingarr.Server.Interfaces.Services.Translation;
using Lingarr.Server.Jobs;
using Lingarr.Server.Models;
using Lingarr.Server.Models.Batch;
using Lingarr.Server.Models.FileSystem;
using Lingarr.Server.Models.Subtitle;
using Lingarr.Server.Models.Translation;
using Lingarr.Server.Services;
using Lingarr.Server.Services.Subtitle;
using Lingarr.Server.Services.Translation;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Lingarr.Server.Tests.Jobs;

public class TranslationJobTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly LingarrDbContext _dbContext;
    private readonly Mock<ISettingService> _settingServiceMock;
    private readonly IEmbeddedSubtitleCacheService _embeddedSubtitleCacheService;
    private readonly TranslationJob _job;
    private readonly string _tempDirectory;

    public TranslationJobTests()
    {
        _connection = new SqliteConnection("Filename=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<LingarrDbContext>()
            .UseSqlite(_connection)
            .Options;

        _dbContext = new LingarrDbContext(options);
        _dbContext.Database.EnsureCreated();

        _tempDirectory = Path.Combine(Path.GetTempPath(), "lingarr-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);

        _settingServiceMock = new Mock<ISettingService>();
        _embeddedSubtitleCacheService = new EmbeddedSubtitleCacheService(
            NullLogger<EmbeddedSubtitleCacheService>.Instance,
            Path.Combine(_tempDirectory, "embedded-subtitle-cache"),
            retention: null);

        var subtitleService = new SubtitleService(NullLogger<SubtitleService>.Instance);
        var extractionService = new SubtitleExtractionService(
            NullLogger<SubtitleExtractionService>.Instance,
            _dbContext,
            _settingServiceMock.Object,
            subtitleService,
            _embeddedSubtitleCacheService,
            Mock.Of<ISubtitleLanguageDetectionService>());

        _job = new TranslationJob(
            NullLogger<TranslationJob>.Instance,
            _settingServiceMock.Object,
            _dbContext,
            Mock.Of<IProgressService>(),
            subtitleService,
            Mock.Of<IScheduleService>(),
            Mock.Of<IStatisticsService>(),
            Mock.Of<ITranslationServiceFactory>(),
            Mock.Of<ITranslationRequestService>(),
            Mock.Of<IBatchFallbackService>(),
            extractionService,
            Mock.Of<ITranslationCancellationService>(),
            Mock.Of<IMediaStateService>(),
            Mock.Of<ICustomMediaStateService>(),
            Mock.Of<IDeferredRepairService>(),
            Mock.Of<IDashboardService>(),
            Mock.Of<ISourceSubtitleSnapshotService>(),
            Mock.Of<ISourceSubtitleResolver>(),
            _embeddedSubtitleCacheService,
            Mock.Of<IUploadWorkspaceService>());

    }

    [Fact]
    public async Task CleanupTemporaryExtractedSubtitleAsync_DeletesFileAndClearsMetadata()
    {
        var movie = CreateMovie(1);
        var subtitlePath = Path.Combine(_tempDirectory, "movie.eng.srt");
        await File.WriteAllTextAsync(
            subtitlePath,
            $"{SubtitleExtractionService.ExtractionMarkerPrefix} StreamIndex=0, Entries=1{Environment.NewLine}{Environment.NewLine}" +
            "1\n00:00:01,000 --> 00:00:02,000\nHello\n");

        movie.EmbeddedSubtitles.Add(new EmbeddedSubtitle
        {
            MovieId = movie.Id,
            StreamIndex = 0,
            Language = "eng",
            CodecName = "subrip",
            IsTextBased = true,
            IsExtracted = true,
            ExtractedPath = subtitlePath
        });

        _dbContext.Movies.Add(movie);
        await _dbContext.SaveChangesAsync();

        var request = new TranslationRequest
        {
            MediaId = movie.Id,
            Title = movie.Title,
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.Pending
        };

        await _job.CleanupTemporaryExtractedSubtitleAsync(request, subtitlePath);

        Assert.False(File.Exists(subtitlePath));

        var embeddedSubtitle = await _dbContext.EmbeddedSubtitles.SingleAsync();
        Assert.False(embeddedSubtitle.IsExtracted);
        Assert.Null(embeddedSubtitle.ExtractedPath);
    }

    [Fact]
    public async Task CleanupTemporaryExtractedSubtitleAsync_ClearsMetadataWhenFileIsAlreadyMissing()
    {
        var movie = CreateMovie(2);
        var subtitlePath = Path.Combine(_tempDirectory, "missing.eng.srt");

        movie.EmbeddedSubtitles.Add(new EmbeddedSubtitle
        {
            MovieId = movie.Id,
            StreamIndex = 1,
            Language = "eng",
            CodecName = "subrip",
            IsTextBased = true,
            IsExtracted = true,
            ExtractedPath = subtitlePath
        });

        _dbContext.Movies.Add(movie);
        await _dbContext.SaveChangesAsync();

        var request = new TranslationRequest
        {
            MediaId = movie.Id,
            Title = movie.Title,
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.Pending
        };

        await _job.CleanupTemporaryExtractedSubtitleAsync(request, subtitlePath);

        var embeddedSubtitle = await _dbContext.EmbeddedSubtitles.SingleAsync(es => es.MovieId == movie.Id);
        Assert.False(embeddedSubtitle.IsExtracted);
        Assert.Null(embeddedSubtitle.ExtractedPath);
    }

    [Fact]
    public async Task CleanSourceSubtitleFile_PreservesExtractionMarkerWhenRewriting()
    {
        var subtitlePath = Path.Combine(_tempDirectory, "clean-source.eng.srt");
        await File.WriteAllTextAsync(
            subtitlePath,
            $"{SubtitleExtractionService.ExtractionMarkerPrefix} StreamIndex=0, Entries=2{Environment.NewLine}{Environment.NewLine}" +
            "1\n00:00:01,000 --> 00:00:02,000\nm 185.89 20.59 b 193.53 20.98 203.71 21.49\n\n" +
            "2\n00:00:03,000 --> 00:00:04,000\nRegular dialogue\n");

        await _job.CleanSourceSubtitleFile(subtitlePath, stripSubtitleFormatting: false);

        Assert.True(SubtitleExtractionService.IsLingarrExtracted(subtitlePath));

        var content = await File.ReadAllTextAsync(subtitlePath);
        Assert.DoesNotContain("m 185.89 20.59", content);
        Assert.Contains("Regular dialogue", content);
    }

    [Fact]
    public async Task ExecuteAsync_WhenSrtContainsDashOnlyCue_PreservesCueInOutput()
    {
        var sourceSubtitlePath = Path.Combine(_tempDirectory, "dash-cue.en.srt");
        await File.WriteAllTextAsync(
            sourceSubtitlePath,
            string.Join(
                Environment.NewLine + Environment.NewLine,
                Enumerable.Range(1, SubtitleExtractionService.MinimumDialogueEntries)
                    .Select(index =>
                    {
                        var start = TimeSpan.FromSeconds(index);
                        var end = TimeSpan.FromSeconds(index + 1);
                        var text = index == 25 ? $"-{Environment.NewLine}-" : $"Hello {index}";
                        return $"{index}{Environment.NewLine}{start:hh\\:mm\\:ss},000 --> {end:hh\\:mm\\:ss},000{Environment.NewLine}{text}";
                    })));

        var movie = CreateMovie(30);
        movie.Path = _tempDirectory;
        var request = new TranslationRequest
        {
            MediaId = movie.Id,
            Title = movie.Title,
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.Pending,
            SubtitleToTranslate = sourceSubtitlePath,
            SourceSubtitleFormat = ".srt",
            SubtitleOutputMode = "match-source",
            RequiredOutputFormats = ".srt",
            IsActive = true
        };

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var subtitleService = new SubtitleService(NullLogger<SubtitleService>.Instance);
        var translationServiceMock = new Mock<ITranslationService>();
        translationServiceMock
            .Setup(service => service.TranslateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((string text, string _, string _, List<string>? _, List<string>? _, CancellationToken _) =>
                text.Replace("Hello", "Czesc", StringComparison.Ordinal));

        var job = BuildExecutableJob(
            subtitleService,
            Mock.Of<ISubtitleExtractionService>(),
            translationServiceMock.Object,
            CreatePassingQualityValidator().Object);

        await job.ExecuteAsync(request.Id, CancellationToken.None);

        var updatedRequest = await _dbContext.TranslationRequests.SingleAsync(item => item.Id == request.Id);
        Assert.NotNull(updatedRequest.TranslatedSubtitle);

        var outputSubtitles = await subtitleService.ReadSubtitles(updatedRequest.TranslatedSubtitle!);
        Assert.Equal(SubtitleExtractionService.MinimumDialogueEntries, outputSubtitles.Count);
        Assert.Equal(
            Enumerable.Range(1, SubtitleExtractionService.MinimumDialogueEntries).ToList(),
            outputSubtitles.Select(item => item.Position).ToList());
        Assert.Equal(["-", "-"], outputSubtitles.Single(item => item.Position == 25).Lines);
    }

    [Fact]
    public async Task ExecuteAsync_WhenOutputFilenameExceedsLimit_WritesFittingShortTagFallback()
    {
        // Media base long enough that the full-tag output (base.pl.lingarr.srt) exceeds
        // the 255-byte filesystem limit while the short-tag fallback (base.pl.-ai-.srt)
        // still fits. The job must skip the too-long candidate and publish the fitting one.
        var longBase = new string('A', 241);
        var mediaFileName = $"{longBase}.mkv";
        var mediaPath = Path.Combine(_tempDirectory, mediaFileName);
        var sourceSubtitlePath = Path.Combine(_tempDirectory, $"{longBase}.en.srt");
        await File.WriteAllTextAsync(mediaPath, string.Empty);
        await File.WriteAllTextAsync(
            sourceSubtitlePath,
            string.Join(
                Environment.NewLine + Environment.NewLine,
                Enumerable.Range(1, SubtitleExtractionService.MinimumDialogueEntries)
                    .Select(index =>
                    {
                        var start = TimeSpan.FromSeconds(index);
                        var end = TimeSpan.FromSeconds(index + 1);
                        return $"{index}{Environment.NewLine}{start:hh\\:mm\\:ss},000 --> {end:hh\\:mm\\:ss},000{Environment.NewLine}Hello {index}";
                    })));

        var movie = CreateMovie(31);
        movie.Path = _tempDirectory;
        movie.FileName = mediaFileName;
        var request = new TranslationRequest
        {
            MediaId = movie.Id,
            Title = movie.Title,
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.Pending,
            SubtitleToTranslate = sourceSubtitlePath,
            SourceSubtitleFormat = ".srt",
            SubtitleOutputMode = "match-source",
            RequiredOutputFormats = ".srt",
            IsActive = true
        };

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var subtitleService = new SubtitleService(NullLogger<SubtitleService>.Instance);
        var translationServiceMock = new Mock<ITranslationService>();
        translationServiceMock
            .Setup(service => service.TranslateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((string text, string _, string _, List<string>? _, List<string>? _, CancellationToken _) =>
                text.Replace("Hello", "Czesc", StringComparison.Ordinal));

        var job = BuildExecutableJob(
            subtitleService,
            Mock.Of<ISubtitleExtractionService>(),
            translationServiceMock.Object,
            CreatePassingQualityValidator().Object,
            settingOverrides: new Dictionary<string, string>
            {
                [SettingKeys.Translation.EmbedInContainer] = "false",
                [SettingKeys.Translation.EmbedWhenPathTooLong] = "false"
            });

        await job.ExecuteAsync(request.Id, CancellationToken.None);

        var updatedRequest = await _dbContext.TranslationRequests.SingleAsync(item => item.Id == request.Id);
        Assert.NotNull(updatedRequest.TranslatedSubtitle);
        Assert.Equal(TranslationStatus.Completed, updatedRequest.Status);
        Assert.EndsWith($"{longBase}.pl.-ai-.srt", updatedRequest.TranslatedSubtitle, StringComparison.Ordinal);
        Assert.True(File.Exists(updatedRequest.TranslatedSubtitle));
    }

    [Fact]
    public async Task BuildOcrTranslationPromptContextAsync_ForEpisode_DoesNotFollowAutoIncludeCycles()
    {
        var show = new Show
        {
            Id = 3001,
            SonarrId = 3001,
            Title = "Ajin",
            Path = "/shows/ajin",
            DateAdded = DateTime.UtcNow
        };
        var season = new Season
        {
            Id = 3002,
            SeasonNumber = 1,
            Path = "/shows/ajin/season-1",
            ShowId = show.Id,
            Show = show
        };
        var episode = new Episode
        {
            Id = 3003,
            SonarrId = 3003,
            EpisodeNumber = 4,
            Title = "Have You Ever Seen a Black Ghost?",
            FileName = "ajin-s01e04.mkv",
            Path = "/shows/ajin/season-1",
            SeasonId = season.Id,
            Season = season
        };
        var subtitle = new EmbeddedSubtitle
        {
            EpisodeId = episode.Id,
            StreamIndex = 1,
            Language = "eng",
            CodecName = "hdmv_pgs_subtitle",
            Title = "Dialogue",
            IsTextBased = false,
            OcrStatus = SubtitleOcrStatus.Succeeded,
            OcrExtractedPath = "/app/config/embedded-subtitle-cache/episode-3003-stream-1-eng.ocr.srt"
        };

        show.Seasons.Add(season);
        season.Episodes.Add(episode);
        episode.EmbeddedSubtitles.Add(subtitle);
        _dbContext.Shows.Add(show);
        await _dbContext.SaveChangesAsync();

        var request = new TranslationRequest
        {
            MediaId = episode.Id,
            MediaType = MediaType.Episode,
            Title = episode.Title,
            SourceLanguage = "en",
            TargetLanguage = "pl",
            SourceSubtitleType = "FullDialogue",
            SubtitleToTranslate = subtitle.OcrExtractedPath,
            Status = TranslationStatus.Pending
        };

        var context = await _job.BuildOcrTranslationPromptContextAsync(
            request,
            subtitle,
            CancellationToken.None);

        Assert.NotNull(context);
        Assert.Equal("Ajin", context.SeriesTitle);
        Assert.Equal(1, context.SeasonNumber);
        Assert.Equal(4, context.EpisodeNumber);
        Assert.Equal("Have You Ever Seen a Black Ghost?", context.EpisodeTitle);
    }

    [Fact]
    public async Task ShouldUseEmbeddedSourceSubtitle_ReturnsFalse_ForExternalSubtitlePath()
    {
        var subtitlePath = Path.Combine(_tempDirectory, "external-source.en.srt");
        await File.WriteAllTextAsync(
            subtitlePath,
            "1\n00:00:01,000 --> 00:00:02,000\nHello\n");

        var selectedSubtitle = new EmbeddedSubtitle
        {
            StreamIndex = 0,
            Language = "eng",
            CodecName = "subrip",
            IsTextBased = true
        };

        var result = TranslationJob.ShouldUseEmbeddedSourceSubtitle(subtitlePath, selectedSubtitle);

        Assert.False(result);
    }

    [Fact]
    public async Task ShouldUseEmbeddedSourceSubtitle_ReturnsTrue_ForLingarrExtractedSubtitlePath()
    {
        var subtitlePath = Path.Combine(_tempDirectory, "embedded-source.eng.srt");
        await File.WriteAllTextAsync(
            subtitlePath,
            $"{SubtitleExtractionService.ExtractionMarkerPrefix} StreamIndex=0, Entries=1{Environment.NewLine}{Environment.NewLine}" +
            "1\n00:00:01,000 --> 00:00:02,000\nHello\n");

        var selectedSubtitle = new EmbeddedSubtitle
        {
            StreamIndex = 0,
            Language = "eng",
            CodecName = "subrip",
            IsTextBased = true
        };

        var result = TranslationJob.ShouldUseEmbeddedSourceSubtitle(subtitlePath, selectedSubtitle);

        Assert.True(result);
    }

    [Fact]
    public async Task ShouldUseEmbeddedSourceSubtitle_ReturnsTrue_ForUsableOcrSubtitlePath()
    {
        var subtitlePath = Path.Combine(_tempDirectory, "movie.eng.ocr.srt");
        await File.WriteAllTextAsync(subtitlePath, "1\n00:00:01,000 --> 00:00:02,000\nAlr.\n");

        var selectedSubtitle = new EmbeddedSubtitle
        {
            StreamIndex = 0,
            Language = "eng",
            CodecName = "hdmv_pgs_subtitle",
            IsTextBased = false,
            OcrStatus = SubtitleOcrStatus.Succeeded,
            OcrExtractedPath = subtitlePath
        };

        var result = TranslationJob.ShouldUseEmbeddedSourceSubtitle(subtitlePath, selectedSubtitle);

        Assert.True(result);
    }

    [Fact]
    public void EmbeddedSourceLanguageMismatchesRequest_ReturnsTrue_WhenSelectedStreamLanguageDiffersFromRequest()
    {
        var request = new TranslationRequest
        {
            SourceLanguage = "en",
            TargetLanguage = "pl",
            Title = "Wrong language source",
            MediaType = MediaType.Episode,
            Status = TranslationStatus.Pending
        };
        var selectedSubtitle = new EmbeddedSubtitle
        {
            StreamIndex = 1,
            Language = "pol",
            CodecName = "subrip",
            IsTextBased = true
        };

        var result = TranslationJob.EmbeddedSourceLanguageMismatchesRequest(request, selectedSubtitle);

        Assert.True(result);
    }

    [Fact]
    public void EmbeddedSourceLanguageMismatchesRequest_ReturnsFalse_WhenSelectedStreamMatchesRequest()
    {
        var request = new TranslationRequest
        {
            SourceLanguage = "en",
            TargetLanguage = "pl",
            Title = "Right language source",
            MediaType = MediaType.Episode,
            Status = TranslationStatus.Pending
        };
        var selectedSubtitle = new EmbeddedSubtitle
        {
            StreamIndex = 2,
            Language = "eng",
            CodecName = "subrip",
            IsTextBased = true
        };

        var result = TranslationJob.EmbeddedSourceLanguageMismatchesRequest(request, selectedSubtitle);

        Assert.False(result);
    }

    [Fact]
    public void EmbeddedSourceLanguageMismatchesRequest_ReturnsFalse_ForAdoptedContradictionStream()
    {
        var request = new TranslationRequest
        {
            SourceLanguage = "en",
            TargetLanguage = "pl",
            Title = "Adopted contradiction source",
            MediaType = MediaType.Episode,
            Status = TranslationStatus.Pending
        };
        var selectedSubtitle = new EmbeddedSubtitle
        {
            StreamIndex = 1,
            Language = "jpn",
            Title = "ASS",
            CodecName = "ass",
            IsTextBased = true,
            IsForced = true,
            DetectedLanguage = "en",
            DetectedLanguageConfidence = 0.96,
            LanguageDetectionMethod = "script-ratio+stopwords",
            LanguageDetectionVersion = SubtitleLanguageHelper.CurrentLanguageDetectionVersion
        };

        var result = TranslationJob.EmbeddedSourceLanguageMismatchesRequest(request, selectedSubtitle);

        Assert.False(result);
    }

    [Theory]
    [InlineData(0.89, 0)]
    [InlineData(0.96, 1)]
    public void EmbeddedSourceLanguageMismatchesRequest_ReturnsTrue_WhenDetectionIsNotTrustworthy(
        double confidence,
        int versionOffset)
    {
        var request = new TranslationRequest
        {
            SourceLanguage = "en",
            TargetLanguage = "pl",
            Title = "Untrusted detection source",
            MediaType = MediaType.Episode,
            Status = TranslationStatus.Pending
        };
        var selectedSubtitle = new EmbeddedSubtitle
        {
            StreamIndex = 1,
            Language = "jpn",
            CodecName = "ass",
            IsTextBased = true,
            DetectedLanguage = "en",
            DetectedLanguageConfidence = confidence,
            LanguageDetectionVersion = SubtitleLanguageHelper.CurrentLanguageDetectionVersion - versionOffset
        };

        var result = TranslationJob.EmbeddedSourceLanguageMismatchesRequest(request, selectedSubtitle);

        Assert.True(result);
    }

    [Fact]
    public void GetUnsafeSourceCancellationReason_ReturnsNull_ForAdoptedContradictionStream()
    {
        var request = new TranslationRequest
        {
            SourceLanguage = "en",
            TargetLanguage = "pl",
            Title = "Adopted contradiction source",
            MediaType = MediaType.Episode,
            Status = TranslationStatus.Pending,
            SourceSubtitleType = SubtitleLanguageHelper.TypeFull,
            SourceSubtitleEntryCount = 274,
            SourceSubtitleFormat = ".ass"
        };
        var selectedSubtitle = new EmbeddedSubtitle
        {
            StreamIndex = 1,
            Language = "jpn",
            Title = "ASS",
            CodecName = "ass",
            IsTextBased = true,
            IsForced = true,
            DetectedLanguage = "en",
            DetectedLanguageConfidence = 0.96,
            LanguageDetectionMethod = "script-ratio+stopwords",
            LanguageDetectionVersion = SubtitleLanguageHelper.CurrentLanguageDetectionVersion
        };
        var settings = new Dictionary<string, string>
        {
            [SettingKeys.Translation.TranslateSupplementalSubtitles] = "false"
        };

        var reason = TranslationJob.GetUnsafeSourceCancellationReason(
            request,
            selectedSubtitle,
            [],
            settings);

        Assert.Null(reason);
    }

    [Fact]
    public void GetUnsafeSourceCancellationReason_ReturnsReason_ForSparseNeutralEmbeddedPrimarySource()
    {
        var request = new TranslationRequest
        {
            SourceLanguage = "en",
            TargetLanguage = "pl",
            Title = "Sparse neutral source",
            MediaType = MediaType.Episode,
            Status = TranslationStatus.Pending,
            SourceSubtitleType = SubtitleLanguageHelper.TypeFull,
            SourceSubtitleEntryCount = 1,
            IsForcedSubtitle = false,
            SourceSubtitleFormat = ".srt"
        };
        var selectedSubtitle = new EmbeddedSubtitle
        {
            StreamIndex = 1,
            Language = "eng",
            Title = "English",
            CodecName = "subrip",
            IsTextBased = true,
            IsForced = false
        };
        var settings = new Dictionary<string, string>
        {
            [SettingKeys.Translation.TranslateSupplementalSubtitles] = "false"
        };

        var reason = TranslationJob.GetUnsafeSourceCancellationReason(
            request,
            selectedSubtitle,
            [
                new SubtitleItem
                {
                    Position = 1,
                    Lines = ["Hello"]
                }
            ],
            settings);

        Assert.NotNull(reason);
        Assert.Contains("only 1 entries", reason);
    }

    [Fact]
    public void GetUnsafeSourceCancellationReason_UsesDurationAwareThresholdWhenProvided()
    {
        var request = new TranslationRequest
        {
            SourceLanguage = "en",
            TargetLanguage = "pl",
            Title = "Short-form dialogue source",
            MediaType = MediaType.Episode,
            Status = TranslationStatus.Pending,
            SourceSubtitleType = SubtitleLanguageHelper.TypeFull,
            SourceSubtitleEntryCount = 33,
            IsForcedSubtitle = false,
            SourceSubtitleFormat = ".srt"
        };
        var settings = new Dictionary<string, string>
        {
            [SettingKeys.Translation.TranslateSupplementalSubtitles] = "false"
        };

        var legacyReason = TranslationJob.GetUnsafeSourceCancellationReason(
            request,
            selectedSubtitle: null,
            [],
            settings);
        var shortFormReason = TranslationJob.GetUnsafeSourceCancellationReason(
            request,
            selectedSubtitle: null,
            [],
            settings,
            SubtitleExtractionService.GetMinimumDialogueEntries(270));
        var strictReason = TranslationJob.GetUnsafeSourceCancellationReason(
            request,
            selectedSubtitle: null,
            [],
            settings,
            minimumDialogueEntries: 40);

        Assert.NotNull(legacyReason);
        Assert.Contains("only 33 entries", legacyReason);
        Assert.Contains("threshold is 50", legacyReason);
        Assert.Null(shortFormReason);
        Assert.NotNull(strictReason);
        Assert.Contains("threshold is 40", strictReason);
    }

    [Fact]
    public void GetUnsafeSourceCancellationReason_ReturnsNoReason_ForFragmentedAssSource()
    {
        var request = new TranslationRequest
        {
            SourceLanguage = "en",
            TargetLanguage = "pl",
            Title = "Fragmented ASS source",
            MediaType = MediaType.Episode,
            Status = TranslationStatus.Pending,
            SourceSubtitleType = SubtitleLanguageHelper.TypeFull,
            SourceSubtitleEntryCount = 600,
            IsForcedSubtitle = false,
            SourceSubtitleFormat = ".ass"
        };
        var settings = new Dictionary<string, string>
        {
            [SettingKeys.Translation.TranslateSupplementalSubtitles] = "false"
        };

        var reason = TranslationJob.GetUnsafeSourceCancellationReason(
            request,
            selectedSubtitle: null,
            Enumerable.Range(1, 600)
                .Select(index => new SubtitleItem
                {
                    Position = index,
                    Lines = ["a"],
                    PlaintextLines = ["a"],
                    SsaDialogue = new SsaDialogue(),
                    SsaFormat = new SsaFormat()
                })
                .ToList(),
            settings);

        Assert.Null(reason);
    }

    [Fact]
    public void GetUnsafeSourceCancellationReason_StillReturnsReason_ForDisabledSupplementalSource()
    {
        var request = new TranslationRequest
        {
            SourceLanguage = "en",
            TargetLanguage = "pl",
            Title = "Forced source",
            MediaType = MediaType.Episode,
            Status = TranslationStatus.Pending,
            SourceSubtitleType = SubtitleLanguageHelper.TypeForced,
            SourceSubtitleEntryCount = 50,
            SourceSubtitleFormat = ".ass"
        };
        var settings = new Dictionary<string, string>
        {
            [SettingKeys.Translation.TranslateSupplementalSubtitles] = "false"
        };

        var reason = TranslationJob.GetUnsafeSourceCancellationReason(
            request,
            selectedSubtitle: null,
            [],
            settings);

        Assert.NotNull(reason);
        Assert.Contains("supplemental subtitle translation is disabled", reason);
    }

    [Fact]
    public void GetUnsafeSourceCancellationReason_StillReturnsReason_ForEmbeddedSourceLanguageMismatch()
    {
        var request = new TranslationRequest
        {
            SourceLanguage = "en",
            TargetLanguage = "pl",
            Title = "Mismatched source",
            MediaType = MediaType.Episode,
            Status = TranslationStatus.Pending,
            SourceSubtitleType = SubtitleLanguageHelper.TypeFull,
            SourceSubtitleEntryCount = 50,
            SourceSubtitleFormat = ".srt"
        };
        var selectedSubtitle = new EmbeddedSubtitle
        {
            StreamIndex = 1,
            Language = "pol",
            CodecName = "subrip",
            IsTextBased = true
        };
        var settings = new Dictionary<string, string>
        {
            [SettingKeys.Translation.TranslateSupplementalSubtitles] = "false"
        };

        var reason = TranslationJob.GetUnsafeSourceCancellationReason(
            request,
            selectedSubtitle,
            [],
            settings);

        Assert.NotNull(reason);
        Assert.Contains("does not match request source language", reason);
    }

    [Fact]
    public async Task ExecuteAsync_WhenSourceIsUnsafe_MarksRequestFailedAndLogsRetryableReason()
    {
        var sourceSubtitlePath = Path.Combine(_tempDirectory, "unsafe-source.en.srt");
        await File.WriteAllTextAsync(
            sourceSubtitlePath,
            "1\n00:00:01,000 --> 00:00:02,000\nHello");

        var movie = CreateMovie(24);
        movie.Path = _tempDirectory;
        var request = CreatePendingMovieRequest(movie, sourceSubtitlePath);
        request.RetryCount = 2;

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var job = BuildExecutableJob(
            new SubtitleService(NullLogger<SubtitleService>.Instance),
            Mock.Of<ISubtitleExtractionService>(),
            Mock.Of<ITranslationService>());

        await job.ExecuteAsync(request.Id, CancellationToken.None);

        var updatedRequest = await _dbContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);
        Assert.Equal(TranslationStatus.Failed, updatedRequest.Status);
        Assert.Null(updatedRequest.CompletedAt);
        Assert.NotNull(updatedRequest.FailedAt);
        Assert.Equal(3, updatedRequest.RetryCount);
        Assert.Null(updatedRequest.IsActive);
        Assert.Null(updatedRequest.NextRetryAt);

        var errorLog = await _dbContext.TranslationRequestLogs
            .Where(log => log.TranslationRequestId == request.Id && log.Level == "Error")
            .SingleAsync();
        Assert.Equal(
            "Translation failed before execution because the selected source is obsolete or unsafe.",
            errorLog.Message);
        Assert.Contains("only 1 entries", errorLog.Details);
    }

    [Fact]
    public async Task ExecuteAsync_WhenAdoptedContradictionStreamPassesUnsafeGate_CompletesTranslation()
    {
        var sourceSubtitlePath = Path.Combine(_tempDirectory, "adopted-contradiction.en.srt");
        await File.WriteAllTextAsync(sourceSubtitlePath, BuildSrtContent(274));

        var movie = CreateMovie(61);
        movie.Path = _tempDirectory;
        var request = CreatePendingMovieRequest(movie, sourceSubtitlePath);
        request.SourceSubtitleType = SubtitleLanguageHelper.TypeFull;

        // Shape of the live Initial D failure: the full dialogue track is tagged jpn but its
        // content is English, and the resolver adopted it while keeping the request language en.
        var selectedSubtitle = new EmbeddedSubtitle
        {
            MovieId = movie.Id,
            StreamIndex = 1,
            Language = "jpn",
            Title = "ASS",
            CodecName = "ass",
            IsTextBased = true,
            IsForced = true,
            DetectedLanguage = "en",
            DetectedLanguageConfidence = 0.96,
            LanguageDetectionMethod = "script-ratio+stopwords",
            LanguageCheckedAt = DateTime.UtcNow,
            LanguageDetectionVersion = SubtitleLanguageHelper.CurrentLanguageDetectionVersion
        };

        _dbContext.Movies.Add(movie);
        _dbContext.EmbeddedSubtitles.Add(selectedSubtitle);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var resolverMock = new Mock<ISourceSubtitleResolver>();
        resolverMock
            .Setup(service => service.PrepareTranslationSourceAsync(
                It.IsAny<TranslationRequest>(),
                It.IsAny<TranslationSourcePreparationOptions>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PreparedTranslationSource(
                sourceSubtitlePath,
                selectedSubtitle,
                SubtitleExtractionService.CountSubtitleEntries(sourceSubtitlePath),
                false));

        var translationServiceMock = new Mock<ITranslationService>();
        translationServiceMock
            .Setup(service => service.TranslateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync("Przetlumaczona linia");

        var job = BuildExecutableJob(
            new SubtitleService(NullLogger<SubtitleService>.Instance),
            Mock.Of<ISubtitleExtractionService>(),
            translationServiceMock.Object,
            sourceSubtitleResolverOverride: resolverMock.Object);

        await job.ExecuteAsync(request.Id, CancellationToken.None);

        var updatedRequest = await _dbContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);
        Assert.Equal(TranslationStatus.Completed, updatedRequest.Status);
        Assert.NotNull(updatedRequest.TranslatedSubtitle);
        translationServiceMock.Verify(
            service => service.TranslateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()),
            Times.AtLeast(1));

        var logs = await _dbContext.TranslationRequestLogs
            .Where(log => log.TranslationRequestId == request.Id)
            .ToListAsync();
        Assert.DoesNotContain(
            logs,
            log => log.Message == "Translation failed before execution because the selected source is obsolete or unsafe.");
    }

    [Fact]
    public async Task TryCancelObsoleteUnsafeSourceAsync_MarksRequestFailedAndPersistsReason()
    {
        var movie = CreateMovie(41);
        movie.Path = _tempDirectory;
        var request = CreateUnsafeSparseMovieRequest(movie, 101, "owner-1");

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var job = BuildUnsafeKillJob(CreateMediaSubtitleProcessorMock(0));

        var cancelled = await job.TryCancelObsoleteUnsafeSourceAsync(
            request,
            selectedSubtitle: null,
            subtitles: [],
            settings: new Dictionary<string, string>(),
            cancellationToken: CancellationToken.None,
            ownershipToken: "owner-1");

        Assert.True(cancelled);

        var updatedRequest = await _dbContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);
        Assert.Equal(TranslationStatus.Failed, updatedRequest.Status);
        Assert.Null(updatedRequest.NextRetryAt);

        var errorLog = await _dbContext.TranslationRequestLogs
            .Where(log => log.TranslationRequestId == request.Id && log.Level == "Error")
            .SingleAsync();
        Assert.Equal(
            "Translation failed before execution because the selected source is obsolete or unsafe.",
            errorLog.Message);
        Assert.Contains("only 1 entries", errorLog.Details);
    }

    [Fact]
    public async Task TryCancelObsoleteUnsafeSourceAsync_WhenMediaNowHasValidSource_ReProcessesOnce()
    {
        var movie = CreateMovie(42);
        movie.Path = _tempDirectory;
        var request = CreateUnsafeSparseMovieRequest(movie, 102, "owner-1");

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var processorMock = CreateMediaSubtitleProcessorMock(1);
        var job = BuildUnsafeKillJob(processorMock);

        var cancelled = await job.TryCancelObsoleteUnsafeSourceAsync(
            request,
            selectedSubtitle: null,
            subtitles: [],
            settings: new Dictionary<string, string>(),
            cancellationToken: CancellationToken.None,
            ownershipToken: "owner-1");

        Assert.True(cancelled);

        var updatedRequest = await _dbContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);
        Assert.Equal(TranslationStatus.Failed, updatedRequest.Status);

        processorMock.Verify(processor => processor.ProcessMediaForceAsync(
            It.IsAny<Lingarr.Core.Interfaces.IMedia>(),
            It.IsAny<MediaType>(),
            It.IsAny<bool>(),
            It.IsAny<bool>(),
            It.IsAny<bool>(),
            It.IsAny<bool>(),
            It.IsAny<int?>(),
            true), Times.Once);
    }

    [Fact]
    public async Task TryCancelObsoleteUnsafeSourceAsync_WhenReProcessFindsNoValidSource_StaysFailedWithoutNewRequest()
    {
        var movie = CreateMovie(43);
        movie.Path = _tempDirectory;
        var request = CreateUnsafeSparseMovieRequest(movie, 103, "owner-1");

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var processorMock = CreateMediaSubtitleProcessorMock(0);
        var job = BuildUnsafeKillJob(processorMock);

        var cancelled = await job.TryCancelObsoleteUnsafeSourceAsync(
            request,
            selectedSubtitle: null,
            subtitles: [],
            settings: new Dictionary<string, string>(),
            cancellationToken: CancellationToken.None,
            ownershipToken: "owner-1");

        Assert.True(cancelled);

        var updatedRequest = await _dbContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);
        Assert.Equal(TranslationStatus.Failed, updatedRequest.Status);
        Assert.Equal(1, await _dbContext.TranslationRequests.CountAsync());

        processorMock.Verify(processor => processor.ProcessMediaForceAsync(
            It.IsAny<Lingarr.Core.Interfaces.IMedia>(),
            It.IsAny<MediaType>(),
            It.IsAny<bool>(),
            It.IsAny<bool>(),
            It.IsAny<bool>(),
            It.IsAny<bool>(),
            It.IsAny<int?>(),
            It.IsAny<bool>()), Times.Once);
    }

    [Fact]
    public async Task TryCancelObsoleteUnsafeSourceAsync_SecondKillWithinWindow_DoesNotReProcessAgain()
    {
        var movie = CreateMovie(44);
        movie.Path = _tempDirectory;
        var firstRequest = CreateUnsafeSparseMovieRequest(movie, 104, "owner-1");
        var secondRequest = CreateUnsafeSparseMovieRequest(movie, 105, "owner-2");
        secondRequest.TargetLanguage = "de";

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.AddRange(firstRequest, secondRequest);
        await _dbContext.SaveChangesAsync();

        var processorMock = CreateMediaSubtitleProcessorMock(1);
        var job = BuildUnsafeKillJob(processorMock);

        var firstCancelled = await job.TryCancelObsoleteUnsafeSourceAsync(
            firstRequest,
            selectedSubtitle: null,
            subtitles: [],
            settings: new Dictionary<string, string>(),
            cancellationToken: CancellationToken.None,
            ownershipToken: "owner-1");
        var secondCancelled = await job.TryCancelObsoleteUnsafeSourceAsync(
            secondRequest,
            selectedSubtitle: null,
            subtitles: [],
            settings: new Dictionary<string, string>(),
            cancellationToken: CancellationToken.None,
            ownershipToken: "owner-2");

        Assert.True(firstCancelled);
        Assert.True(secondCancelled);

        var requests = await _dbContext.TranslationRequests
            .AsNoTracking()
            .OrderBy(item => item.Id)
            .ToListAsync();
        Assert.All(requests, item => Assert.Equal(TranslationStatus.Failed, item.Status));

        // Only the first kill triggered auto-recovery; the second was suppressed by the
        // 60-minute window.
        processorMock.Verify(processor => processor.ProcessMediaForceAsync(
            It.IsAny<Lingarr.Core.Interfaces.IMedia>(),
            It.IsAny<MediaType>(),
            It.IsAny<bool>(),
            It.IsAny<bool>(),
            It.IsAny<bool>(),
            It.IsAny<bool>(),
            It.IsAny<int?>(),
            It.IsAny<bool>()), Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_WhenConfiguredSubtitleValidationBlocksSource_MarksRequestFailedAndLogsRetryableReason()
    {
        var sourceSubtitlePath = Path.Combine(_tempDirectory, "validation-blocked.en.srt");
        await File.WriteAllTextAsync(sourceSubtitlePath, BuildSrtContent(1));

        var movie = CreateMovie(25);
        movie.Path = _tempDirectory;
        var request = CreatePendingMovieRequest(movie, sourceSubtitlePath);

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var translationServiceMock = new Mock<ITranslationService>();
        var job = BuildExecutableJob(
            new SubtitleService(NullLogger<SubtitleService>.Instance),
            Mock.Of<ISubtitleExtractionService>(),
            translationServiceMock.Object,
            settingOverrides: new Dictionary<string, string>
            {
                [SettingKeys.SubtitleValidation.ValidateSubtitles] = "true"
            });

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => job.ExecuteAsync(request.Id, CancellationToken.None));

        var updatedRequest = await _dbContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);
        Assert.Equal(TranslationStatus.Failed, updatedRequest.Status);
        Assert.Null(updatedRequest.CompletedAt);
        Assert.Equal(1, updatedRequest.RetryCount);
        Assert.NotNull(updatedRequest.NextRetryAt);
        Assert.Null(updatedRequest.IsActive);

        var logs = await _dbContext.TranslationRequestLogs
            .Where(log => log.TranslationRequestId == request.Id)
            .OrderBy(log => log.Id)
            .ToListAsync();
        Assert.Contains(logs, log =>
            log.Level == "Warning" &&
            log.Message == "Configured subtitle validation blocked this translation.");
        Assert.Contains(logs, log =>
            log.Level == "Error" &&
            log.Message.StartsWith("Translation failed: Configured subtitle validation blocked this translation.") &&
            log.Details?.Contains("failed one or more configured safety checks") == true);
        translationServiceMock.Verify(service => service.TranslateAsync(
            It.IsAny<string>(),
            It.IsAny<string>(),
            It.IsAny<string>(),
            It.IsAny<List<string>?>(),
            It.IsAny<List<string>?>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task HandleCancellation_MarksActiveRequestCancelled()
    {
        var translationRequestServiceMock = new Mock<ITranslationRequestService>();
        translationRequestServiceMock
            .Setup(service => service.ClearMediaHash(It.IsAny<TranslationRequest>()))
            .Returns(Task.CompletedTask);
        translationRequestServiceMock
            .Setup(service => service.UpdateActiveCount())
            .ReturnsAsync(0);
        var progressServiceMock = new Mock<IProgressService>();
        progressServiceMock
            .Setup(service => service.Emit(It.IsAny<TranslationRequest>(), It.IsAny<int>()))
            .Returns(Task.CompletedTask);
        var job = BuildStateTransitionJob(
            translationRequestServiceMock.Object,
            progressServiceMock.Object);
        var request = new TranslationRequest
        {
            Title = "Explicitly cancelled request",
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.InProgress,
            IsActive = true
        };

        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        await job.HandleCancellation(request);

        var persistedRequest = await _dbContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);
        Assert.Equal(TranslationStatus.Cancelled, persistedRequest.Status);
        Assert.NotNull(persistedRequest.CompletedAt);
        Assert.Null(persistedRequest.IsActive);
    }

    [Fact]
    public async Task HandleCancellation_HoldsAttemptOwnershipWhileDeletingCheckpoint()
    {
        var checkpointServiceMock = new Mock<ITranslationCheckpointService>();
        checkpointServiceMock
            .Setup(service => service.DeleteAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Returns(async (int requestId, CancellationToken _) =>
            {
                var currentRequest = await _dbContext.TranslationRequests
                    .AsNoTracking()
                    .SingleAsync(item => item.Id == requestId);

                Assert.Equal(TranslationStatus.InProgress, currentRequest.Status);
                Assert.StartsWith("cancellation:", currentRequest.JobId);
                Assert.Null(await TranslationWorkerService.TryClaimPendingRequestAsync(
                    _dbContext,
                    requestId,
                    CancellationToken.None));
            });

        var job = BuildStateTransitionJob(
            Mock.Of<ITranslationRequestService>(),
            Mock.Of<IProgressService>(),
            checkpointServiceMock.Object);
        var request = new TranslationRequest
        {
            Title = "Checkpoint cancellation race",
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.InProgress,
            IsActive = true,
            JobId = "old-attempt"
        };

        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        await job.HandleCancellation(request, "old-attempt");

        var persistedRequest = await _dbContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);
        Assert.Equal(TranslationStatus.Cancelled, persistedRequest.Status);
        Assert.Null(persistedRequest.JobId);
        checkpointServiceMock.Verify(
            service => service.DeleteAsync(
                request.Id,
                It.IsAny<CancellationToken>(),
                It.Is<string?>(token => token != null && token.StartsWith("cancellation:", StringComparison.Ordinal))),
            Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_WhenOwnershipIsLostDuringCancellationRegistration_DoesNotStartTranslation()
    {
        var request = new TranslationRequest
        {
            Title = "Delayed registration ownership race",
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.InProgress,
            IsActive = true,
            JobId = "old-attempt"
        };
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var settingsServiceMock = new Mock<ISettingService>();
        settingsServiceMock
            .Setup(service => service.GetSettings(It.IsAny<IEnumerable<string>>()))
            .ReturnsAsync((IEnumerable<string> keys) =>
            {
                var settings = keys.ToDictionary(key => key, _ => string.Empty);
                settings[SettingKeys.Translation.ServiceType] = "mock";
                settings[SettingKeys.SubtitleValidation.ValidateSubtitles] = "false";
                return settings;
            });

        var translationFactoryMock = new Mock<ITranslationServiceFactory>();
        translationFactoryMock
            .Setup(factory => factory.CreateTranslationService(It.IsAny<string>()))
            .Returns(Mock.Of<ITranslationService>());

        using var registrationSource = new CancellationTokenSource();
        var cancellationServiceMock = new Mock<ITranslationCancellationService>();
        cancellationServiceMock
            .Setup(service => service.RegisterJob(request.Id, "old-attempt"))
            .Callback(() =>
            {
                request.JobId = "replacement-attempt";
                _dbContext.SaveChanges();
            })
            .Returns(registrationSource.Token);
        cancellationServiceMock
            .Setup(service => service.UnregisterJob(request.Id, registrationSource.Token))
            .Returns(true);

        var subtitleService = new SubtitleService(NullLogger<SubtitleService>.Instance);
        var job = new TranslationJob(
            NullLogger<TranslationJob>.Instance,
            settingsServiceMock.Object,
            _dbContext,
            Mock.Of<IProgressService>(),
            subtitleService,
            Mock.Of<IScheduleService>(),
            Mock.Of<IStatisticsService>(),
            translationFactoryMock.Object,
            Mock.Of<ITranslationRequestService>(),
            Mock.Of<IBatchFallbackService>(),
            Mock.Of<ISubtitleExtractionService>(),
            cancellationServiceMock.Object,
            Mock.Of<IMediaStateService>(),
            Mock.Of<ICustomMediaStateService>(),
            Mock.Of<IDeferredRepairService>(),
            Mock.Of<IDashboardService>(),
            Mock.Of<ISourceSubtitleSnapshotService>(),
            Mock.Of<ISourceSubtitleResolver>(),
            _embeddedSubtitleCacheService,
            Mock.Of<IUploadWorkspaceService>());

        var exception = await Record.ExceptionAsync(() => job.ExecuteAsync(
            request.Id,
            "old-attempt",
            CancellationToken.None));

        Assert.Null(exception);
        translationFactoryMock.Verify(
            factory => factory.CreateTranslationService(It.IsAny<string>()),
            Times.Never);
        cancellationServiceMock.Verify(
            service => service.RegisterJob(request.Id, "old-attempt"),
            Times.Once);
        cancellationServiceMock.Verify(
            service => service.UnregisterJob(request.Id, registrationSource.Token),
            Times.Once);

        var persistedRequest = await _dbContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);
        Assert.Equal(TranslationStatus.InProgress, persistedRequest.Status);
        Assert.Equal("replacement-attempt", persistedRequest.JobId);
    }

    [Fact]
    public async Task ExecuteAsync_WhenHostStopsMidTranslation_LeavesRequestAndCheckpointForTheWorkerToRequeue()
    {
        var request = await AddInProgressRequestAsync("Host stops mid-translation", "worker-attempt");
        using var hostStopping = new CancellationTokenSource();
        using var userCancellation = new CancellationTokenSource();
        var checkpointServiceMock = new Mock<ITranslationCheckpointService>();
        var job = BuildJobThatIsCancelledWhileReadingSettings(
            request,
            "worker-attempt",
            userCancellation,
            cancelWhileReadingSettings: hostStopping,
            checkpointServiceMock.Object);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => job.ExecuteAsync(
            request.Id,
            "worker-attempt",
            hostStopping.Token));

        var persistedRequest = await _dbContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);
        Assert.Equal(TranslationStatus.InProgress, persistedRequest.Status);
        Assert.Equal("worker-attempt", persistedRequest.JobId);
        checkpointServiceMock.Verify(
            service => service.DeleteAsync(It.IsAny<int>(), It.IsAny<CancellationToken>(), It.IsAny<string?>()),
            Times.Never);
        checkpointServiceMock.Verify(
            service => service.DeleteAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_WhenUserCancelsMidTranslation_MarksRequestCancelled()
    {
        var request = await AddInProgressRequestAsync("User cancels mid-translation", "worker-attempt");
        using var hostStopping = new CancellationTokenSource();
        using var userCancellation = new CancellationTokenSource();
        var checkpointServiceMock = new Mock<ITranslationCheckpointService>();
        var job = BuildJobThatIsCancelledWhileReadingSettings(
            request,
            "worker-attempt",
            userCancellation,
            cancelWhileReadingSettings: userCancellation,
            checkpointServiceMock.Object);

        await job.ExecuteAsync(request.Id, "worker-attempt", hostStopping.Token);

        var persistedRequest = await _dbContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);
        Assert.Equal(TranslationStatus.Cancelled, persistedRequest.Status);
        checkpointServiceMock.Verify(
            service => service.DeleteAsync(
                request.Id,
                It.IsAny<CancellationToken>(),
                It.Is<string?>(token => token != null && token.StartsWith("cancellation:", StringComparison.Ordinal))),
            Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_WhenUserCancelsAsTheHostStops_MarksRequestCancelled()
    {
        var request = await AddInProgressRequestAsync("User cancels as the host stops", "worker-attempt");
        using var hostStopping = new CancellationTokenSource();
        using var userCancellation = new CancellationTokenSource();
        using var userCancelsWithTheHost = hostStopping.Token.Register(userCancellation.Cancel);
        var job = BuildJobThatIsCancelledWhileReadingSettings(
            request,
            "worker-attempt",
            userCancellation,
            cancelWhileReadingSettings: hostStopping,
            Mock.Of<ITranslationCheckpointService>());

        await job.ExecuteAsync(request.Id, "worker-attempt", hostStopping.Token);

        var persistedRequest = await _dbContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);
        Assert.Equal(TranslationStatus.Cancelled, persistedRequest.Status);
    }

    private async Task<TranslationRequest> AddInProgressRequestAsync(string title, string ownershipToken)
    {
        var request = new TranslationRequest
        {
            Title = title,
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.InProgress,
            IsActive = true,
            JobId = ownershipToken
        };
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();
        return request;
    }

    /// <summary>
    /// A job whose first settings read cancels <paramref name="cancelWhileReadingSettings"/> and
    /// throws the resulting cancellation, as an in-flight provider call would.
    /// </summary>
    private TranslationJob BuildJobThatIsCancelledWhileReadingSettings(
        TranslationRequest request,
        string ownershipToken,
        CancellationTokenSource userCancellation,
        CancellationTokenSource cancelWhileReadingSettings,
        ITranslationCheckpointService checkpointService)
    {
        var settingsServiceMock = new Mock<ISettingService>();
        settingsServiceMock
            .Setup(service => service.GetSettings(It.IsAny<IEnumerable<string>>()))
            .Returns(() =>
            {
                cancelWhileReadingSettings.Cancel();
                return Task.FromException<Dictionary<string, string>>(
                    new OperationCanceledException(cancelWhileReadingSettings.Token));
            });

        var cancellationServiceMock = new Mock<ITranslationCancellationService>();
        cancellationServiceMock
            .Setup(service => service.RegisterJob(request.Id, ownershipToken))
            .Returns(userCancellation.Token);
        cancellationServiceMock
            .Setup(service => service.UnregisterJob(request.Id, userCancellation.Token))
            .Returns(true);

        return new TranslationJob(
            NullLogger<TranslationJob>.Instance,
            settingsServiceMock.Object,
            _dbContext,
            Mock.Of<IProgressService>(),
            new SubtitleService(NullLogger<SubtitleService>.Instance),
            Mock.Of<IScheduleService>(),
            Mock.Of<IStatisticsService>(),
            Mock.Of<ITranslationServiceFactory>(),
            Mock.Of<ITranslationRequestService>(),
            Mock.Of<IBatchFallbackService>(),
            Mock.Of<ISubtitleExtractionService>(),
            cancellationServiceMock.Object,
            Mock.Of<IMediaStateService>(),
            Mock.Of<ICustomMediaStateService>(),
            Mock.Of<IDeferredRepairService>(),
            Mock.Of<IDashboardService>(),
            Mock.Of<ISourceSubtitleSnapshotService>(),
            Mock.Of<ISourceSubtitleResolver>(),
            _embeddedSubtitleCacheService,
            Mock.Of<IUploadWorkspaceService>(),
            translationCheckpointService: checkpointService);
    }

    [Fact]
    public async Task TryCancelObsoleteUnsafeSource_HoldsAttemptOwnershipWhileDeletingCheckpoint()
    {
        var checkpointServiceMock = new Mock<ITranslationCheckpointService>();
        checkpointServiceMock
            .Setup(service => service.DeleteAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Returns(async (int requestId, CancellationToken _) =>
            {
                var currentRequest = await _dbContext.TranslationRequests
                    .AsNoTracking()
                    .SingleAsync(item => item.Id == requestId);

                Assert.Equal(TranslationStatus.InProgress, currentRequest.Status);
                Assert.StartsWith("unsafe-source:", currentRequest.JobId);
                Assert.Null(await TranslationWorkerService.TryClaimPendingRequestAsync(
                    _dbContext,
                    requestId,
                    CancellationToken.None));
            });

        var requestServiceMock = new Mock<ITranslationRequestService>();
        requestServiceMock
            .Setup(service => service.ClearMediaHash(It.IsAny<TranslationRequest>()))
            .Returns(Task.CompletedTask);
        requestServiceMock
            .Setup(service => service.UpdateActiveCount())
            .ReturnsAsync(0);
        var progressServiceMock = new Mock<IProgressService>();
        progressServiceMock
            .Setup(service => service.Emit(It.IsAny<TranslationRequest>(), It.IsAny<int>()))
            .Returns(Task.CompletedTask);
        var job = BuildStateTransitionJob(
            requestServiceMock.Object,
            progressServiceMock.Object,
            checkpointServiceMock.Object);
        var request = new TranslationRequest
        {
            Title = "Checkpoint failure race",
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.InProgress,
            IsActive = true,
            JobId = "old-attempt",
            SourceSubtitleEntryCount = 1
        };

        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var failed = await job.TryCancelObsoleteUnsafeSourceAsync(
            request,
            selectedSubtitle: null,
            subtitles: [],
            new Dictionary<string, string>
            {
                [SettingKeys.Translation.TranslateSupplementalSubtitles] = "false"
            },
            CancellationToken.None,
            "old-attempt");

        Assert.True(failed);
        var persistedRequest = await _dbContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);
        Assert.Equal(TranslationStatus.Failed, persistedRequest.Status);
        Assert.Null(persistedRequest.JobId);
        checkpointServiceMock.Verify(
            service => service.DeleteAsync(
                request.Id,
                It.IsAny<CancellationToken>(),
                It.Is<string?>(token => token != null && token.StartsWith("unsafe-source:", StringComparison.Ordinal))),
            Times.Once);
    }

    [Theory]
    [InlineData(TranslationStatus.Failed)]
    [InlineData(TranslationStatus.Completed)]
    [InlineData(TranslationStatus.Interrupted)]
    [InlineData(TranslationStatus.Cancelled)]
    public async Task TryCancelObsoleteUnsafeSourceAsync_DoesNotOverwriteTerminalRequest(
        TranslationStatus terminalStatus)
    {
        var request = new TranslationRequest
        {
            Title = "Unsafe source request",
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.InProgress,
            IsActive = true,
            SourceSubtitleEntryCount = 1,
            RetryCount = 2
        };

        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var externalContextOptions = new DbContextOptionsBuilder<LingarrDbContext>()
            .UseSqlite(_connection)
            .Options;
        await using (var externalContext = new LingarrDbContext(externalContextOptions))
        {
            await externalContext.TranslationRequests
                .Where(item => item.Id == request.Id)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.Status, terminalStatus)
                    .SetProperty(item => item.IsActive, (bool?)null));
        }

        var shouldStop = await _job.TryCancelObsoleteUnsafeSourceAsync(
            request,
            selectedSubtitle: null,
            subtitles: [],
            new Dictionary<string, string>
            {
                [SettingKeys.Translation.TranslateSupplementalSubtitles] = "false"
            },
            CancellationToken.None);

        Assert.True(shouldStop);

        var persistedRequest = await _dbContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);
        Assert.Equal(terminalStatus, persistedRequest.Status);
        Assert.Null(persistedRequest.IsActive);
        Assert.Equal(2, persistedRequest.RetryCount);
        Assert.Empty(await _dbContext.TranslationRequestLogs
            .Where(log => log.TranslationRequestId == request.Id)
            .ToListAsync());
    }

    [Theory]
    [InlineData(TranslationStatus.Failed)]
    [InlineData(TranslationStatus.Completed)]
    [InlineData(TranslationStatus.Interrupted)]
    [InlineData(TranslationStatus.Cancelled)]
    public async Task HandleCancellation_DoesNotDowngradeTerminalRequest(TranslationStatus terminalStatus)
    {
        var request = new TranslationRequest
        {
            Title = "Terminal request",
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.InProgress,
            IsActive = true
        };

        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var externalContextOptions = new DbContextOptionsBuilder<LingarrDbContext>()
            .UseSqlite(_connection)
            .Options;
        await using (var externalContext = new LingarrDbContext(externalContextOptions))
        {
            await externalContext.TranslationRequests
                .Where(item => item.Id == request.Id)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.Status, terminalStatus)
                    .SetProperty(item => item.IsActive, (bool?)null));
        }

        await _job.HandleCancellation(request);

        var persistedRequest = await _dbContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);
        Assert.Equal(terminalStatus, persistedRequest.Status);
        Assert.Null(persistedRequest.IsActive);
    }

    [Fact]
    public async Task HandleCompletion_PersistsOutputMetadataWhenRequestIsStillInProgress()
    {
        var translationRequestServiceMock = new Mock<ITranslationRequestService>();
        translationRequestServiceMock
            .Setup(service => service.UpdateActiveCount())
            .ReturnsAsync(0);
        var progressServiceMock = new Mock<IProgressService>();

        var job = BuildStateTransitionJob(
            translationRequestServiceMock.Object,
            progressServiceMock.Object);
        var request = new TranslationRequest
        {
            Title = "Completing request",
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.InProgress,
            IsActive = true
        };

        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        request.TranslatedSubtitle = "/movies/movie.pl.srt";
        request.GeneratedOutputFormats = ".srt";
        request.GeneratedSubtitlePaths = "[\"/movies/movie.pl.srt\"]";

        var completed = await job.HandleCompletion(
            request,
            ["/movies/movie.pl.srt"],
            CancellationToken.None);

        Assert.True(completed);

        var persistedRequest = await _dbContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);
        Assert.Equal(TranslationStatus.Completed, persistedRequest.Status);
        Assert.Null(persistedRequest.IsActive);
        Assert.Equal("/movies/movie.pl.srt", persistedRequest.TranslatedSubtitle);
        Assert.Equal(".srt", persistedRequest.GeneratedOutputFormats);
        Assert.Equal("[\"/movies/movie.pl.srt\"]", persistedRequest.GeneratedSubtitlePaths);
        translationRequestServiceMock.Verify(service => service.UpdateActiveCount(), Times.Once);
        progressServiceMock.Verify(
            service => service.Emit(It.IsAny<TranslationRequest>(), 100),
            Times.Once);
    }

    [Fact]
    public async Task HandleCompletion_WhenAttemptOwnerChanges_DoesNotCompleteNewAttempt()
    {
        var translationRequestServiceMock = new Mock<ITranslationRequestService>();
        translationRequestServiceMock
            .Setup(service => service.UpdateActiveCount())
            .ReturnsAsync(0);
        var progressServiceMock = new Mock<IProgressService>();
        var job = BuildStateTransitionJob(
            translationRequestServiceMock.Object,
            progressServiceMock.Object);
        var request = new TranslationRequest
        {
            Title = "Stale completion request",
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.InProgress,
            IsActive = true,
            JobId = "old-attempt",
            TranslatedSubtitle = "/movies/old.pl.srt",
            GeneratedOutputFormats = ".srt",
            GeneratedSubtitlePaths = "[\"/movies/old.pl.srt\"]"
        };

        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        await _dbContext.TranslationRequests
            .Where(item => item.Id == request.Id)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.JobId, "new-attempt")
                .SetProperty(item => item.Status, TranslationStatus.InProgress));

        request.TranslatedSubtitle = "/movies/stale.pl.srt";
        var completed = await job.HandleCompletion(
            request,
            ["/movies/stale.pl.srt"],
            CancellationToken.None);

        var persistedRequest = await _dbContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);

        Assert.False(completed);
        Assert.Equal(TranslationStatus.InProgress, persistedRequest.Status);
        Assert.Equal("new-attempt", persistedRequest.JobId);
        Assert.Equal("/movies/old.pl.srt", persistedRequest.TranslatedSubtitle);
        translationRequestServiceMock.Verify(service => service.UpdateActiveCount(), Times.Never);
        progressServiceMock.Verify(
            service => service.Emit(It.IsAny<TranslationRequest>(), It.IsAny<int>()),
            Times.Never);
    }

    [Fact]
    public async Task TryMarkGenericFailureAsync_WhenAttemptOwnerChanges_DoesNotFailNewAttempt()
    {
        var translationRequestServiceMock = new Mock<ITranslationRequestService>();
        translationRequestServiceMock
            .Setup(service => service.UpdateActiveCount())
            .ReturnsAsync(0);
        var job = BuildStateTransitionJob(
            translationRequestServiceMock.Object,
            Mock.Of<IProgressService>());
        var request = new TranslationRequest
        {
            Title = "Stale failure request",
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.InProgress,
            IsActive = true,
            JobId = "old-attempt",
            RetryCount = 1
        };

        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        await _dbContext.TranslationRequests
            .Where(item => item.Id == request.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.JobId, "new-attempt"));

        var failed = await job.TryMarkGenericFailureAsync(
            request,
            DateTime.UtcNow,
            DateTime.UtcNow.AddHours(1),
            CancellationToken.None);

        var persistedRequest = await _dbContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);

        Assert.False(failed);
        Assert.Equal(TranslationStatus.InProgress, persistedRequest.Status);
        Assert.Equal("new-attempt", persistedRequest.JobId);
        Assert.Equal(1, persistedRequest.RetryCount);
        translationRequestServiceMock.Verify(service => service.UpdateActiveCount(), Times.Never);
    }

    [Fact]
    public async Task HandleProviderPause_WhenAttemptOwnerChanges_DoesNotPauseNewAttempt()
    {
        var translationRequestServiceMock = new Mock<ITranslationRequestService>();
        translationRequestServiceMock
            .Setup(service => service.UpdateActiveCount())
            .ReturnsAsync(0);
        var job = BuildStateTransitionJob(
            translationRequestServiceMock.Object,
            Mock.Of<IProgressService>());
        var request = new TranslationRequest
        {
            Title = "Stale pause request",
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.InProgress,
            IsActive = true,
            JobId = "old-attempt",
            RetryCount = 1
        };

        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        await _dbContext.TranslationRequests
            .Where(item => item.Id == request.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.JobId, "new-attempt"));

        var paused = await job.HandleProviderPause(
            request,
            new ProviderPauseException(
                "gemini",
                "temporary provider limit",
                DateTime.UtcNow.AddMinutes(5)),
            [],
            CancellationToken.None);

        var persistedRequest = await _dbContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);

        Assert.False(paused);
        Assert.Equal(TranslationStatus.InProgress, persistedRequest.Status);
        Assert.Equal("new-attempt", persistedRequest.JobId);
        Assert.Equal(1, persistedRequest.RetryCount);
    }

    [Fact]
    public async Task HandleCancellation_WhenAttemptOwnerChanges_DoesNotCancelNewAttempt()
    {
        var job = BuildStateTransitionJob(
            Mock.Of<ITranslationRequestService>(),
            Mock.Of<IProgressService>());
        var request = new TranslationRequest
        {
            Title = "Stale cancellation request",
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.InProgress,
            IsActive = true,
            JobId = "old-attempt"
        };

        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        await _dbContext.TranslationRequests
            .Where(item => item.Id == request.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.JobId, "new-attempt"));

        await job.HandleCancellation(request);

        var persistedRequest = await _dbContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);

        Assert.Equal(TranslationStatus.InProgress, persistedRequest.Status);
        Assert.Equal("new-attempt", persistedRequest.JobId);
    }

    [Theory]
    [InlineData(TranslationStatus.Failed)]
    [InlineData(TranslationStatus.Completed)]
    [InlineData(TranslationStatus.Interrupted)]
    [InlineData(TranslationStatus.Cancelled)]
    public async Task HandleCompletion_DoesNotOverwriteTerminalRequest(TranslationStatus terminalStatus)
    {
        var translationRequestServiceMock = new Mock<ITranslationRequestService>();
        translationRequestServiceMock
            .Setup(service => service.UpdateActiveCount())
            .ReturnsAsync(0);
        var progressServiceMock = new Mock<IProgressService>();
        var job = BuildStateTransitionJob(
            translationRequestServiceMock.Object,
            progressServiceMock.Object);

        var request = new TranslationRequest
        {
            Title = "Terminal completion request",
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.InProgress,
            IsActive = true,
            TranslatedSubtitle = "/movies/old.pl.srt",
            GeneratedOutputFormats = ".srt",
            GeneratedSubtitlePaths = "[\"/movies/old.pl.srt\"]"
        };

        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        request.TranslatedSubtitle = "/movies/new.pl.srt";
        request.GeneratedOutputFormats = ".ass,.srt";
        request.GeneratedSubtitlePaths = "[\"/movies/new.pl.ass\",\"/movies/new.pl.srt\"]";

        var externalContextOptions = new DbContextOptionsBuilder<LingarrDbContext>()
            .UseSqlite(_connection)
            .Options;
        await using (var externalContext = new LingarrDbContext(externalContextOptions))
        {
            await externalContext.TranslationRequests
                .Where(item => item.Id == request.Id)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.Status, terminalStatus)
                    .SetProperty(item => item.IsActive, (bool?)null));
        }

        var completed = await job.HandleCompletion(
            request,
            ["/movies/new.pl.ass", "/movies/new.pl.srt"],
            CancellationToken.None);

        Assert.False(completed);

        var persistedRequest = await _dbContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);
        Assert.Equal(terminalStatus, persistedRequest.Status);
        Assert.Null(persistedRequest.IsActive);
        Assert.Equal("/movies/old.pl.srt", persistedRequest.TranslatedSubtitle);
        Assert.Equal(".srt", persistedRequest.GeneratedOutputFormats);
        Assert.Equal("[\"/movies/old.pl.srt\"]", persistedRequest.GeneratedSubtitlePaths);
        translationRequestServiceMock.Verify(service => service.UpdateActiveCount(), Times.Never);
        progressServiceMock.Verify(
            service => service.Emit(It.IsAny<TranslationRequest>(), It.IsAny<int>()),
            Times.Never);
    }

    [Fact]
    public async Task HandleProviderPause_WhenRequestIsInProgress_PersistsPauseAndRunsWinnerSideEffects()
    {
        var translationRequestServiceMock = new Mock<ITranslationRequestService>();
        translationRequestServiceMock
            .Setup(service => service.UpdateActiveCount())
            .ReturnsAsync(0);
        var progressServiceMock = new Mock<IProgressService>();
        var job = BuildStateTransitionJob(
            translationRequestServiceMock.Object,
            progressServiceMock.Object);
        var request = new TranslationRequest
        {
            Title = "Provider pause request",
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.InProgress,
            IsActive = true,
            RetryCount = 2,
            Progress = 37
        };

        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var paused = await job.HandleProviderPause(
            request,
            new ProviderPauseException(
                "gemini",
                "Gemini rate limit exceeded",
                DateTime.UtcNow.AddMinutes(5)),
            [],
            CancellationToken.None);

        Assert.True(paused);

        var persistedRequest = await _dbContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);
        Assert.Equal(TranslationStatus.Paused, persistedRequest.Status);
        Assert.True(persistedRequest.IsActive);
        Assert.Equal(3, persistedRequest.RetryCount);
        Assert.Equal("Gemini rate limit exceeded", persistedRequest.PauseReason);
        Assert.Equal("gemini", persistedRequest.PausedProvider);
        Assert.NotNull(persistedRequest.PausedAt);
        Assert.NotNull(persistedRequest.NextRetryAt);
        Assert.Null(persistedRequest.CompletedAt);
        Assert.Single(await _dbContext.TranslationRequestLogs
            .Where(log => log.TranslationRequestId == request.Id && log.Level == "Warning")
            .ToListAsync());
        translationRequestServiceMock.Verify(service => service.UpdateActiveCount(), Times.Once);
        progressServiceMock.Verify(
            service => service.Emit(It.Is<TranslationRequest>(item => item.Id == request.Id), 37),
            Times.Once);
    }

    [Fact]
    public async Task HandleProviderPause_ForTokenLimit_ResumesAtTheResetAndIsNotCountedAsARetry()
    {
        var translationRequestServiceMock = new Mock<ITranslationRequestService>();
        translationRequestServiceMock
            .Setup(service => service.UpdateActiveCount())
            .ReturnsAsync(0);
        var job = BuildStateTransitionJob(
            translationRequestServiceMock.Object,
            new Mock<IProgressService>().Object);
        // Three earlier pauses: a flaky-provider pause would now back off to a fixed 5 minutes.
        var request = new TranslationRequest
        {
            Title = "Token limit pause request",
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.InProgress,
            IsActive = true,
            RetryCount = 3
        };
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();
        var resetAt = DateTime.UtcNow.AddHours(6);

        var paused = await job.HandleProviderPause(
            request,
            new TokenLimitReachedException("gemini", tokensUsed: 5_100_000, tokenLimit: 5_000_000, resetAt),
            [],
            CancellationToken.None);

        Assert.True(paused);
        var persistedRequest = await _dbContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);
        Assert.Equal(TranslationStatus.Paused, persistedRequest.Status);
        Assert.Equal("gemini", persistedRequest.PausedProvider);
        Assert.Contains("5,000,000", persistedRequest.PauseReason);
        Assert.NotNull(persistedRequest.NextRetryAt);
        Assert.True(
            Math.Abs((persistedRequest.NextRetryAt.Value - resetAt).TotalSeconds) < 2,
            $"Expected the pause to last until {resetAt:u} but it ends at {persistedRequest.NextRetryAt:u}");
        Assert.Equal(3, persistedRequest.RetryCount);
    }

    [Theory]
    [InlineData(TranslationStatus.Failed)]
    [InlineData(TranslationStatus.Completed)]
    [InlineData(TranslationStatus.Interrupted)]
    [InlineData(TranslationStatus.Cancelled)]
    public async Task HandleProviderPause_DoesNotOverwriteTerminalRequest(TranslationStatus terminalStatus)
    {
        var translationRequestServiceMock = new Mock<ITranslationRequestService>();
        translationRequestServiceMock
            .Setup(service => service.UpdateActiveCount())
            .ReturnsAsync(0);
        var progressServiceMock = new Mock<IProgressService>();
        var job = BuildStateTransitionJob(
            translationRequestServiceMock.Object,
            progressServiceMock.Object);
        var request = new TranslationRequest
        {
            Title = "Terminal provider pause request",
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.InProgress,
            IsActive = true,
            RetryCount = 2
        };

        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var externalContextOptions = new DbContextOptionsBuilder<LingarrDbContext>()
            .UseSqlite(_connection)
            .Options;
        await using (var externalContext = new LingarrDbContext(externalContextOptions))
        {
            await externalContext.TranslationRequests
                .Where(item => item.Id == request.Id)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.Status, terminalStatus)
                    .SetProperty(item => item.IsActive, (bool?)null));
        }

        var paused = await job.HandleProviderPause(
            request,
            new ProviderPauseException(
                "gemini",
                "Gemini rate limit exceeded",
                DateTime.UtcNow.AddMinutes(5)),
            [],
            CancellationToken.None);

        Assert.False(paused);

        var persistedRequest = await _dbContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);
        Assert.Equal(terminalStatus, persistedRequest.Status);
        Assert.Null(persistedRequest.IsActive);
        Assert.Equal(2, persistedRequest.RetryCount);
        Assert.Empty(await _dbContext.TranslationRequestLogs
            .Where(log => log.TranslationRequestId == request.Id)
            .ToListAsync());
        translationRequestServiceMock.Verify(service => service.UpdateActiveCount(), Times.Never);
        progressServiceMock.Verify(
            service => service.Emit(It.IsAny<TranslationRequest>(), It.IsAny<int>()),
            Times.Never);
    }

    [Theory]
    [InlineData(TranslationStatus.Failed)]
    [InlineData(TranslationStatus.Completed)]
    [InlineData(TranslationStatus.Interrupted)]
    [InlineData(TranslationStatus.Cancelled)]
    public async Task TryMarkGenericFailureAsync_DoesNotOverwriteTerminalRequest(
        TranslationStatus terminalStatus)
    {
        var translationRequestServiceMock = new Mock<ITranslationRequestService>();
        translationRequestServiceMock
            .Setup(service => service.UpdateActiveCount())
            .ReturnsAsync(0);
        var job = BuildStateTransitionJob(
            translationRequestServiceMock.Object,
            Mock.Of<IProgressService>());
        var request = new TranslationRequest
        {
            Title = "Terminal generic failure request",
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.InProgress,
            IsActive = true,
            RetryCount = 2
        };

        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var externalContextOptions = new DbContextOptionsBuilder<LingarrDbContext>()
            .UseSqlite(_connection)
            .Options;
        await using (var externalContext = new LingarrDbContext(externalContextOptions))
        {
            await externalContext.TranslationRequests
                .Where(item => item.Id == request.Id)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.Status, terminalStatus)
                    .SetProperty(item => item.IsActive, (bool?)null));
        }

        var failed = await job.TryMarkGenericFailureAsync(
            request,
            DateTime.UtcNow,
            DateTime.UtcNow.AddHours(1),
            CancellationToken.None);

        Assert.False(failed);

        var persistedRequest = await _dbContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);
        Assert.Equal(terminalStatus, persistedRequest.Status);
        Assert.Null(persistedRequest.IsActive);
        Assert.Equal(2, persistedRequest.RetryCount);
        translationRequestServiceMock.Verify(service => service.UpdateActiveCount(), Times.Never);
    }

    [Theory]
    [InlineData(TranslationStatus.Failed)]
    [InlineData(TranslationStatus.Completed)]
    [InlineData(TranslationStatus.Interrupted)]
    [InlineData(TranslationStatus.Cancelled)]
    public async Task ExecuteAsync_WhenGenericFailureLosesTerminalRace_DoesNotOverwriteWinnerOrRunFailureSideEffects(
        TranslationStatus terminalStatus)
    {
        var sourceSubtitlePath = Path.Combine(_tempDirectory, "generic-failure-race.en.srt");
        await File.WriteAllTextAsync(sourceSubtitlePath, BuildSrtContent(50));

        var movie = CreateMovie(25);
        movie.Path = _tempDirectory;
        var request = CreatePendingMovieRequest(movie, sourceSubtitlePath);
        request.TranslatedSubtitle = "/movies/winner.pl.srt";

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var externalContextOptions = new DbContextOptionsBuilder<LingarrDbContext>()
            .UseSqlite(_connection)
            .Options;
        await using var externalContext = new LingarrDbContext(externalContextOptions);

        var translationServiceMock = new Mock<ITranslationService>();
        translationServiceMock
            .Setup(service => service.TranslateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .Returns(async (
                string _,
                string _,
                string _,
                List<string>? _,
                List<string>? _,
                CancellationToken _) =>
            {
                await externalContext.TranslationRequests
                    .Where(item => item.Id == request.Id)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(item => item.Status, terminalStatus)
                        .SetProperty(item => item.IsActive, (bool?)null)
                        .SetProperty(item => item.TranslatedSubtitle, "/movies/winner.pl.srt"));
                throw new TranslationException("stale generic failure");
            });

        var translationRequestServiceMock = new Mock<ITranslationRequestService>();
        translationRequestServiceMock
            .Setup(service => service.UpdateTranslationRequest(
                It.IsAny<TranslationRequest>(),
                It.IsAny<TranslationStatus>(),
                It.IsAny<string?>()))
            .ReturnsAsync((TranslationRequest value, TranslationStatus status, string? _) =>
            {
                value.Status = status;
                value.IsActive = status == TranslationStatus.InProgress;
                return value;
            });
        translationRequestServiceMock
            .Setup(service => service.ClearMediaHash(It.IsAny<TranslationRequest>()))
            .Returns(Task.CompletedTask);
        translationRequestServiceMock
            .Setup(service => service.UpdateActiveCount())
            .ReturnsAsync(0);

        var job = BuildExecutableJob(
            new SubtitleService(NullLogger<SubtitleService>.Instance),
            Mock.Of<ISubtitleExtractionService>(),
            translationServiceMock.Object,
            translationRequestServiceOverride: translationRequestServiceMock.Object);

        await job.ExecuteAsync(request.Id, CancellationToken.None);

        var persistedRequest = await externalContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);
        Assert.Equal(terminalStatus, persistedRequest.Status);
        Assert.Equal("/movies/winner.pl.srt", persistedRequest.TranslatedSubtitle);
        translationRequestServiceMock.Verify(
            service => service.UpdateTranslationRequest(
                It.IsAny<TranslationRequest>(),
                TranslationStatus.Failed,
                It.IsAny<string?>()),
            Times.Never);
        translationRequestServiceMock.Verify(
            service => service.ClearMediaHash(It.IsAny<TranslationRequest>()),
            Times.Never);
        translationRequestServiceMock.Verify(service => service.UpdateActiveCount(), Times.Never);
        Assert.Empty(await externalContext.TranslationRequestLogs
            .Where(log => log.TranslationRequestId == request.Id)
            .ToListAsync());
    }

    [Fact]
    public async Task ExecuteAsync_WhenCompletionLosesRace_DoesNotOverwriteNewerRetryOutput()
    {
        var sourceSubtitlePath = Path.Combine(_tempDirectory, "completion-race.en.srt");
        var outputPath = Path.Combine(_tempDirectory, "completion-race.pl.srt");
        await File.WriteAllTextAsync(sourceSubtitlePath, BuildSrtContent(50));

        var movie = CreateMovie(26);
        movie.Path = _tempDirectory;
        var request = CreatePendingMovieRequest(movie, sourceSubtitlePath);

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var externalContextOptions = new DbContextOptionsBuilder<LingarrDbContext>()
            .UseSqlite(_connection)
            .Options;
        await using var externalContext = new LingarrDbContext(externalContextOptions);

        var subtitleServiceMock = new Mock<ISubtitleService>();
        string? stagedPath = null;
        subtitleServiceMock
            .Setup(service => service.ReadSubtitles(sourceSubtitlePath))
            .ReturnsAsync(BuildSubtitleItems(50));
        subtitleServiceMock
            .Setup(service => service.CreateFallbackPaths(
                sourceSubtitlePath,
                "pl",
                "lingarr",
                "-ai-",
                ".srt",
                null))
            .Returns([outputPath]);
        subtitleServiceMock
            .Setup(service => service.WriteSubtitles(
                It.IsAny<string>(),
                It.IsAny<List<SubtitleItem>>(),
                It.IsAny<bool>()))
            .Returns(async (string path, List<SubtitleItem> subtitles, bool _) =>
            {
                stagedPath = path;
                await File.WriteAllTextAsync(path, "stale worker output");
                await File.WriteAllTextAsync(outputPath, "newer retry output");
                var generatedSubtitlePaths = JsonSerializer.Serialize(new[] { outputPath });
                await externalContext.TranslationRequests
                    .Where(item => item.Id == request.Id)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(item => item.Status, TranslationStatus.Completed)
                        .SetProperty(item => item.IsActive, (bool?)null)
                        .SetProperty(item => item.TranslatedSubtitle, outputPath)
                        .SetProperty(item => item.GeneratedSubtitlePaths, generatedSubtitlePaths));
            });

        var translationServiceMock = new Mock<ITranslationService>();
        translationServiceMock
            .Setup(service => service.TranslateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync("Czesc");

        var job = BuildExecutableJob(
            subtitleServiceMock.Object,
            Mock.Of<ISubtitleExtractionService>(),
            translationServiceMock.Object,
            CreatePassingQualityValidator().Object);

        await job.ExecuteAsync(request.Id, CancellationToken.None);

        var persistedRequest = await externalContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);
        Assert.Equal(TranslationStatus.Completed, persistedRequest.Status);
        Assert.Equal("newer retry output", await File.ReadAllTextAsync(outputPath));
        Assert.NotNull(stagedPath);
        Assert.False(File.Exists(stagedPath));
    }

    [Fact]
    public async Task GetPreExistingExtractedSubtitlePathsAsync_FindsExistingAssExtraction()
    {
        var movie = CreateMovie(3);
        var subtitlePath = Path.Combine(_tempDirectory, "movie-3.eng.ass");
        await File.WriteAllTextAsync(
            subtitlePath,
            $"{SubtitleExtractionService.ExtractionMarkerPrefix} StreamIndex=0, Entries=1{Environment.NewLine}{Environment.NewLine}" +
            "Dialogue: 0,0:00:01.00,0:00:02.00,Default,,0,0,0,,{\\an7}Hello");

        movie.EmbeddedSubtitles.Add(new EmbeddedSubtitle
        {
            MovieId = movie.Id,
            StreamIndex = 0,
            Language = "eng",
            CodecName = "ass",
            IsTextBased = true,
            IsExtracted = true,
            ExtractedPath = subtitlePath
        });

        _dbContext.Movies.Add(movie);
        await _dbContext.SaveChangesAsync();

        var existingPaths = await _job.GetPreExistingExtractedSubtitlePathsAsync(
            movie.Id,
            MediaType.Movie,
            "en");

        Assert.Contains(subtitlePath, existingPaths);
        Assert.True(TranslationJob.IsPreExistingExtractionPath(subtitlePath, existingPaths));
        Assert.DoesNotContain(Path.Combine(_tempDirectory, "movie-3.en.srt"), existingPaths);
    }

    [Fact]
    public async Task ExecuteAsync_FallbackPreservesCachedEmbeddedAssFile_WhenInitialSourceIsEmpty()
    {
        var sourceSubtitlePath = Path.Combine(_tempDirectory, "movie-4.external.en.srt");
        await File.WriteAllTextAsync(sourceSubtitlePath, string.Empty);

        var extractedAssPath = Path.Combine(_tempDirectory, "movie-4.eng.ass");
        await File.WriteAllTextAsync(
            extractedAssPath,
            BuildExtractedAssContent(streamIndex: 2, entries: 50));

        var movie = CreateMovie(4);
        movie.EmbeddedSubtitles.Add(new EmbeddedSubtitle
        {
            MovieId = movie.Id,
            StreamIndex = 2,
            Language = "eng",
            CodecName = "ass",
            IsTextBased = true,
            IsExtracted = true,
            ExtractedPath = extractedAssPath
        });

        var request = new TranslationRequest
        {
            MediaId = movie.Id,
            Title = movie.Title,
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            WorkloadKind = TranslationWorkloadKind.CustomSource,
            Status = TranslationStatus.Pending,
            SubtitleToTranslate = sourceSubtitlePath
        };

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var settingServiceMock = new Mock<ISettingService>();
        settingServiceMock
            .Setup(service => service.GetSettings(It.IsAny<IEnumerable<string>>()))
            .ReturnsAsync((IEnumerable<string> keys) =>
            {
                var settings = new Dictionary<string, string>();
                foreach (var key in keys)
                {
                    settings[key] = string.Empty;
                }

                settings[SettingKeys.SubtitleValidation.ValidateSubtitles] = "false";
                settings[SettingKeys.Translation.UseBatchTranslation] = "false";
                return settings;
            });

        var subtitleServiceMock = new Mock<ISubtitleService>();
        subtitleServiceMock
            .Setup(service => service.ReadSubtitles(sourceSubtitlePath))
            .ReturnsAsync([]);
        subtitleServiceMock
            .Setup(service => service.ReadSubtitles(extractedAssPath))
            .ReturnsAsync(BuildSubtitleItems(50));

        var extractionServiceMock = new Mock<ISubtitleExtractionService>();
        extractionServiceMock
            .Setup(service => service.TryExtractEmbeddedSubtitleForRequestAsync(
                request.MediaId!.Value,
                request.MediaType,
                request.SourceLanguage,
                It.IsAny<List<int>?>(),
                It.IsAny<int?>()))
            .ReturnsAsync(extractedAssPath);
        extractionServiceMock
            .Setup(service => service.ClearExtractionMetadataAsync(It.IsAny<int>(), It.IsAny<MediaType>(), It.IsAny<string>()))
            .Returns(Task.CompletedTask);

        var translationServiceMock = new Mock<ITranslationService>();
        translationServiceMock
            .Setup(service => service.TranslateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TranslationException("forced-test-failure"));

        var translationServiceFactoryMock = new Mock<ITranslationServiceFactory>();
        translationServiceFactoryMock
            .Setup(factory => factory.CreateTranslationService(It.IsAny<string>()))
            .Returns(translationServiceMock.Object);

        var translationRequestServiceMock = new Mock<ITranslationRequestService>();
        translationRequestServiceMock
            .Setup(service => service.UpdateTranslationRequest(
                It.IsAny<TranslationRequest>(),
                It.IsAny<TranslationStatus>(),
                It.IsAny<string?>()))
            .ReturnsAsync((TranslationRequest value, TranslationStatus status, string? _) =>
            {
                value.Status = status;
                value.IsActive = status == TranslationStatus.InProgress;
                return value;
            });
        translationRequestServiceMock
            .Setup(service => service.ClearMediaHash(It.IsAny<TranslationRequest>()))
            .Returns(Task.CompletedTask);
        translationRequestServiceMock
            .Setup(service => service.UpdateActiveCount())
            .ReturnsAsync(0);

        var cancellationServiceMock = new Mock<ITranslationCancellationService>();
        cancellationServiceMock
            .Setup(service => service.RegisterJob(It.IsAny<int>()))
            .Returns(CancellationToken.None);

        var progressServiceMock = new Mock<IProgressService>();
        progressServiceMock
            .Setup(service => service.Emit(It.IsAny<TranslationRequest>(), It.IsAny<int>()))
            .Returns(Task.CompletedTask);

        var mediaStateServiceMock = new Mock<IMediaStateService>();
        mediaStateServiceMock
            .Setup(service => service.UpdateStateAsync(It.IsAny<Lingarr.Core.Interfaces.IMedia>(), It.IsAny<MediaType>(), It.IsAny<bool>()))
            .ReturnsAsync(TranslationState.Unknown);

        var dashboardServiceMock = new Mock<IDashboardService>();
        dashboardServiceMock
            .Setup(service => service.LogError(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string?>()))
            .Returns(Task.CompletedTask);

        var sourceSnapshotServiceMock = new Mock<ISourceSubtitleSnapshotService>();
        sourceSnapshotServiceMock
            .Setup(service => service.CreateEmbeddedSnapshot(It.IsAny<EmbeddedSubtitle>(), It.IsAny<string>()))
            .Returns(new SourceSubtitleSnapshot
            {
                Version = SourceSubtitleSnapshot.CurrentVersion,
                SourceType = SourceSubtitleSnapshot.EmbeddedType,
                SourceLanguage = "en",
                Identity = "embedded:2",
                Fingerprint = "fingerprint-embedded",
                StreamIndex = 2
            });
        sourceSnapshotServiceMock
            .Setup(service => service.CreateExternalSnapshot(It.IsAny<string>(), It.IsAny<string>()))
            .Returns(new SourceSubtitleSnapshot
            {
                Version = SourceSubtitleSnapshot.CurrentVersion,
                SourceType = SourceSubtitleSnapshot.ExternalType,
                SourceLanguage = "en",
                Identity = "external",
                Fingerprint = "fingerprint-external",
                FileSizeBytes = 0
            });
        var sourceSubtitleResolverMock = new Mock<ISourceSubtitleResolver>();
        SetupPreparedTranslationSource(sourceSubtitleResolverMock);
        sourceSubtitleResolverMock
            .Setup(service => service.ResolveReadableSourcePathAsync(
                It.IsAny<TranslationRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((TranslationRequest value, CancellationToken _) => value.SubtitleToTranslate);

        var job = new TranslationJob(
            NullLogger<TranslationJob>.Instance,
            settingServiceMock.Object,
            _dbContext,
            progressServiceMock.Object,
            subtitleServiceMock.Object,
            Mock.Of<IScheduleService>(),
            Mock.Of<IStatisticsService>(),
            translationServiceFactoryMock.Object,
            translationRequestServiceMock.Object,
            Mock.Of<IBatchFallbackService>(),
            extractionServiceMock.Object,
            cancellationServiceMock.Object,
            mediaStateServiceMock.Object,
            Mock.Of<ICustomMediaStateService>(),
            Mock.Of<IDeferredRepairService>(),
            dashboardServiceMock.Object,
            sourceSnapshotServiceMock.Object,
            sourceSubtitleResolverMock.Object,
            _embeddedSubtitleCacheService,
            Mock.Of<IUploadWorkspaceService>());

        await Assert.ThrowsAsync<MissingTranslationException>(() => job.ExecuteAsync(request.Id, CancellationToken.None));

        Assert.True(File.Exists(extractedAssPath));
        var updatedRequest = await _dbContext.TranslationRequests.SingleAsync(item => item.Id == request.Id);
        Assert.Equal(extractedAssPath, updatedRequest.SubtitleToTranslate);
        Assert.Equal(".ass", updatedRequest.SourceSubtitleFormat);
        Assert.Equal(".ass", updatedRequest.RequiredOutputFormats);
        Assert.Equal("match-source", updatedRequest.SubtitleOutputMode);
        extractionServiceMock.Verify(service => service.TryExtractEmbeddedSubtitleForRequestAsync(
            request.MediaId!.Value,
            request.MediaType,
            request.SourceLanguage,
            It.IsAny<List<int>?>(),
            It.IsAny<int?>()), Times.Once);
        extractionServiceMock.Verify(service => service.ClearExtractionMetadataAsync(
            It.IsAny<int>(),
            It.IsAny<MediaType>(),
            It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_FallbackPreservesNewlyCachedEmbeddedAssFile_WhenMetadataIsPersistedDuringExtraction()
    {
        var sourceSubtitlePath = Path.Combine(_tempDirectory, "movie-5.external.en.srt");
        await File.WriteAllTextAsync(sourceSubtitlePath, string.Empty);
        var extractedAssPath = Path.Combine(_tempDirectory, "movie-5.eng.ass");

        var movie = CreateMovie(5);
        var fallbackSubtitle = new EmbeddedSubtitle
        {
            MovieId = movie.Id,
            StreamIndex = 3,
            Language = "eng",
            CodecName = "ass",
            IsTextBased = true,
            IsExtracted = false
        };
        movie.EmbeddedSubtitles.Add(fallbackSubtitle);

        var request = new TranslationRequest
        {
            MediaId = movie.Id,
            Title = movie.Title,
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            WorkloadKind = TranslationWorkloadKind.CustomSource,
            Status = TranslationStatus.Pending,
            SubtitleToTranslate = sourceSubtitlePath
        };

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var settingServiceMock = new Mock<ISettingService>();
        settingServiceMock
            .Setup(service => service.GetSettings(It.IsAny<IEnumerable<string>>()))
            .ReturnsAsync((IEnumerable<string> keys) =>
            {
                var settings = new Dictionary<string, string>();
                foreach (var key in keys)
                {
                    settings[key] = string.Empty;
                }

                settings[SettingKeys.SubtitleValidation.ValidateSubtitles] = "false";
                settings[SettingKeys.Translation.UseBatchTranslation] = "false";
                return settings;
            });

        var subtitleServiceMock = new Mock<ISubtitleService>();
        subtitleServiceMock
            .Setup(service => service.ReadSubtitles(sourceSubtitlePath))
            .ReturnsAsync([]);
        subtitleServiceMock
            .Setup(service => service.ReadSubtitles(extractedAssPath))
            .ReturnsAsync(BuildSubtitleItems(50));

        var extractionServiceMock = new Mock<ISubtitleExtractionService>();
        extractionServiceMock
            .Setup(service => service.TryExtractEmbeddedSubtitleForRequestAsync(
                request.MediaId!.Value,
                request.MediaType,
                request.SourceLanguage,
                It.IsAny<List<int>?>(),
                It.IsAny<int?>()))
            .Callback<int, MediaType, string, List<int>?, int?>((_, _, _, _, _) =>
            {
                File.WriteAllText(
                    extractedAssPath,
                    BuildExtractedAssContent(streamIndex: 3, entries: 50));

                fallbackSubtitle.IsExtracted = true;
                fallbackSubtitle.ExtractedPath = extractedAssPath;
                _dbContext.SaveChanges();
            })
            .ReturnsAsync(extractedAssPath);
        extractionServiceMock
            .Setup(service => service.ClearExtractionMetadataAsync(It.IsAny<int>(), It.IsAny<MediaType>(), It.IsAny<string>()))
            .Returns(Task.CompletedTask);

        var translationServiceMock = new Mock<ITranslationService>();
        translationServiceMock
            .Setup(service => service.TranslateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TranslationException("forced-test-failure"));

        var translationServiceFactoryMock = new Mock<ITranslationServiceFactory>();
        translationServiceFactoryMock
            .Setup(factory => factory.CreateTranslationService(It.IsAny<string>()))
            .Returns(translationServiceMock.Object);

        var translationRequestServiceMock = new Mock<ITranslationRequestService>();
        translationRequestServiceMock
            .Setup(service => service.UpdateTranslationRequest(
                It.IsAny<TranslationRequest>(),
                It.IsAny<TranslationStatus>(),
                It.IsAny<string?>()))
            .ReturnsAsync((TranslationRequest value, TranslationStatus status, string? _) =>
            {
                value.Status = status;
                value.IsActive = status == TranslationStatus.InProgress;
                return value;
            });
        translationRequestServiceMock
            .Setup(service => service.ClearMediaHash(It.IsAny<TranslationRequest>()))
            .Returns(Task.CompletedTask);
        translationRequestServiceMock
            .Setup(service => service.UpdateActiveCount())
            .ReturnsAsync(0);

        var cancellationServiceMock = new Mock<ITranslationCancellationService>();
        cancellationServiceMock
            .Setup(service => service.RegisterJob(It.IsAny<int>()))
            .Returns(CancellationToken.None);

        var progressServiceMock = new Mock<IProgressService>();
        progressServiceMock
            .Setup(service => service.Emit(It.IsAny<TranslationRequest>(), It.IsAny<int>()))
            .Returns(Task.CompletedTask);

        var mediaStateServiceMock = new Mock<IMediaStateService>();
        mediaStateServiceMock
            .Setup(service => service.UpdateStateAsync(It.IsAny<Lingarr.Core.Interfaces.IMedia>(), It.IsAny<MediaType>(), It.IsAny<bool>()))
            .ReturnsAsync(TranslationState.Unknown);

        var dashboardServiceMock = new Mock<IDashboardService>();
        dashboardServiceMock
            .Setup(service => service.LogError(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string?>()))
            .Returns(Task.CompletedTask);

        var sourceSnapshotServiceMock = new Mock<ISourceSubtitleSnapshotService>();
        sourceSnapshotServiceMock
            .Setup(service => service.CreateEmbeddedSnapshot(It.IsAny<EmbeddedSubtitle>(), It.IsAny<string>()))
            .Returns(new SourceSubtitleSnapshot
            {
                Version = SourceSubtitleSnapshot.CurrentVersion,
                SourceType = SourceSubtitleSnapshot.EmbeddedType,
                SourceLanguage = "en",
                Identity = "embedded:3",
                Fingerprint = "fingerprint-embedded",
                StreamIndex = 3
            });
        sourceSnapshotServiceMock
            .Setup(service => service.CreateExternalSnapshot(It.IsAny<string>(), It.IsAny<string>()))
            .Returns(new SourceSubtitleSnapshot
            {
                Version = SourceSubtitleSnapshot.CurrentVersion,
                SourceType = SourceSubtitleSnapshot.ExternalType,
                SourceLanguage = "en",
                Identity = "external",
                Fingerprint = "fingerprint-external",
                FileSizeBytes = 0
            });
        var sourceSubtitleResolverMock = new Mock<ISourceSubtitleResolver>();
        SetupPreparedTranslationSource(sourceSubtitleResolverMock);
        sourceSubtitleResolverMock
            .Setup(service => service.ResolveReadableSourcePathAsync(
                It.IsAny<TranslationRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((TranslationRequest value, CancellationToken _) => value.SubtitleToTranslate);

        var job = new TranslationJob(
            NullLogger<TranslationJob>.Instance,
            settingServiceMock.Object,
            _dbContext,
            progressServiceMock.Object,
            subtitleServiceMock.Object,
            Mock.Of<IScheduleService>(),
            Mock.Of<IStatisticsService>(),
            translationServiceFactoryMock.Object,
            translationRequestServiceMock.Object,
            Mock.Of<IBatchFallbackService>(),
            extractionServiceMock.Object,
            cancellationServiceMock.Object,
            mediaStateServiceMock.Object,
            Mock.Of<ICustomMediaStateService>(),
            Mock.Of<IDeferredRepairService>(),
            dashboardServiceMock.Object,
            sourceSnapshotServiceMock.Object,
            sourceSubtitleResolverMock.Object,
            _embeddedSubtitleCacheService,
            Mock.Of<IUploadWorkspaceService>());

        await Assert.ThrowsAsync<MissingTranslationException>(() => job.ExecuteAsync(request.Id, CancellationToken.None));

        Assert.True(File.Exists(extractedAssPath));
        var updatedRequest = await _dbContext.TranslationRequests.SingleAsync(item => item.Id == request.Id);
        Assert.Equal(extractedAssPath, updatedRequest.SubtitleToTranslate);
        Assert.Equal(".ass", updatedRequest.SourceSubtitleFormat);
        Assert.Equal(".ass", updatedRequest.RequiredOutputFormats);
        Assert.Equal("match-source", updatedRequest.SubtitleOutputMode);
        extractionServiceMock.Verify(service => service.ClearExtractionMetadataAsync(
            request.MediaId!.Value,
            request.MediaType,
            extractedAssPath), Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_DualAssOutput_RefreshesStaleQueuedOutputModeAndStoresAllGeneratedSubtitlePaths()
    {
        var sourceSubtitlePath = Path.Combine(_tempDirectory, "movie-6.en.ass");
        await File.WriteAllTextAsync(
            sourceSubtitlePath,
            BuildAssContent(50));

        var movie = CreateMovie(6);
        movie.Path = _tempDirectory;
        var request = new TranslationRequest
        {
            MediaId = movie.Id,
            Title = movie.Title,
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            WorkloadItemKey = "library:Movie:6",
            Status = TranslationStatus.Pending,
            SubtitleToTranslate = sourceSubtitlePath,
            SourceSubtitleFormat = ".ass",
            SubtitleOutputMode = "match-source",
            RequiredOutputFormats = ".ass",
            IsActive = true
        };

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var settingServiceMock = new Mock<ISettingService>();
        settingServiceMock
            .Setup(service => service.GetSettings(It.IsAny<IEnumerable<string>>()))
            .ReturnsAsync((IEnumerable<string> keys) =>
            {
                var settings = keys.ToDictionary(key => key, _ => string.Empty);
                settings[SettingKeys.Translation.ServiceType] = "mock";
                settings[SettingKeys.Translation.FixOverlappingSubtitles] = "false";
                settings[SettingKeys.Translation.StripSubtitleFormatting] = "false";
                settings[SettingKeys.Translation.AddTranslatorInfo] = "false";
                settings[SettingKeys.SubtitleValidation.ValidateSubtitles] = "false";
                settings[SettingKeys.Translation.AiContextPromptEnabled] = "false";
                settings[SettingKeys.Translation.UseBatchTranslation] = "false";
                settings[SettingKeys.Translation.RemoveLanguageTag] = "true";
                settings[SettingKeys.Translation.UseSubtitleTagging] = "true";
                settings[SettingKeys.Translation.SubtitleTag] = "lingarr";
                settings[SettingKeys.Translation.SubtitleTagShort] = "-ai-";
                settings[SettingKeys.Translation.SubtitleOutputMode] = "both";
                settings[SettingKeys.Translation.MaxBatchSplitAttempts] = "3";
                settings[SettingKeys.Translation.BatchRetryMode] = "deferred";
                settings[SettingKeys.Translation.RepairContextRadius] = "10";
                settings[SettingKeys.Translation.RepairMaxRetries] = "1";
                settings[SettingKeys.Translation.StripAssDrawingCommands] = "false";
                settings[SettingKeys.Translation.CleanSourceAssDrawings] = "false";
                settings[SettingKeys.Translation.BatchContextEnabled] = "false";
                return settings;
            });

        var subtitleService = new SubtitleService(NullLogger<SubtitleService>.Instance);
        var translationServiceMock = new Mock<ITranslationService>();
        translationServiceMock
            .Setup(service => service.TranslateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync("Czesc");

        var translationServiceFactoryMock = new Mock<ITranslationServiceFactory>();
        translationServiceFactoryMock
            .Setup(factory => factory.CreateTranslationService("mock"))
            .Returns(translationServiceMock.Object);

        var translationRequestServiceMock = new Mock<ITranslationRequestService>();
        translationRequestServiceMock
            .Setup(service => service.UpdateTranslationRequest(
                It.IsAny<TranslationRequest>(),
                It.IsAny<TranslationStatus>(),
                It.IsAny<string?>()))
            .ReturnsAsync((TranslationRequest value, TranslationStatus status, string? _) =>
            {
                value.Status = status;
                value.IsActive = status == TranslationStatus.InProgress;
                return value;
            });
        translationRequestServiceMock
            .Setup(service => service.UpdateActiveCount())
            .ReturnsAsync(0);

        var cancellationServiceMock = new Mock<ITranslationCancellationService>();
        cancellationServiceMock
            .Setup(service => service.RegisterJob(It.IsAny<int>()))
            .Returns(CancellationToken.None);

        var progressServiceMock = new Mock<IProgressService>();
        progressServiceMock
            .Setup(service => service.Emit(It.IsAny<TranslationRequest>(), It.IsAny<int>()))
            .Returns(Task.CompletedTask);

        var mediaStateServiceMock = new Mock<IMediaStateService>();
        mediaStateServiceMock
            .Setup(service => service.UpdateStateAsync(It.IsAny<Lingarr.Core.Interfaces.IMedia>(), It.IsAny<MediaType>(), It.IsAny<bool>()))
            .ReturnsAsync(TranslationState.Complete);

        var statisticsServiceMock = new Mock<IStatisticsService>();
        statisticsServiceMock
            .Setup(service => service.UpdateTranslationStatisticsFromSubtitles(
                It.IsAny<TranslationRequest>(),
                It.IsAny<string>(),
                It.IsAny<List<SubtitleItem>>()))
            .ReturnsAsync(0);

        var sourceSnapshotServiceMock = new Mock<ISourceSubtitleSnapshotService>();
        sourceSnapshotServiceMock
            .Setup(service => service.CreateExternalSnapshot(It.IsAny<string>(), It.IsAny<string>()))
            .Returns(new SourceSubtitleSnapshot
            {
                Version = SourceSubtitleSnapshot.CurrentVersion,
                SourceType = SourceSubtitleSnapshot.ExternalType,
                SourceLanguage = "en",
                Identity = "external",
                Fingerprint = "fingerprint-external",
                FileSizeBytes = 1
            });
        var sourceSubtitleResolverMock = new Mock<ISourceSubtitleResolver>();
        SetupPreparedTranslationSource(sourceSubtitleResolverMock);
        sourceSubtitleResolverMock
            .Setup(service => service.ResolveReadableSourcePathAsync(
                It.IsAny<TranslationRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((TranslationRequest value, CancellationToken _) => value.SubtitleToTranslate);

        var job = new TranslationJob(
            NullLogger<TranslationJob>.Instance,
            settingServiceMock.Object,
            _dbContext,
            progressServiceMock.Object,
            subtitleService,
            Mock.Of<IScheduleService>(),
            statisticsServiceMock.Object,
            translationServiceFactoryMock.Object,
            translationRequestServiceMock.Object,
            Mock.Of<IBatchFallbackService>(),
            Mock.Of<ISubtitleExtractionService>(),
            cancellationServiceMock.Object,
            mediaStateServiceMock.Object,
            Mock.Of<ICustomMediaStateService>(),
            Mock.Of<IDeferredRepairService>(),
            Mock.Of<IDashboardService>(),
            sourceSnapshotServiceMock.Object,
            sourceSubtitleResolverMock.Object,
            _embeddedSubtitleCacheService,
            Mock.Of<IUploadWorkspaceService>());

        await job.ExecuteAsync(request.Id, CancellationToken.None);

        var updatedRequest = await _dbContext.TranslationRequests.SingleAsync(item => item.Id == request.Id);
        var generatedPaths = JsonSerializer.Deserialize<List<string>>(updatedRequest.GeneratedSubtitlePaths!);

        Assert.Equal(".ass,.srt", updatedRequest.GeneratedOutputFormats);
        Assert.Equal(".ass,.srt", updatedRequest.RequiredOutputFormats);
        Assert.Equal("both", updatedRequest.SubtitleOutputMode);
        Assert.NotNull(generatedPaths);
        Assert.Equal(2, generatedPaths.Count);
        Assert.Contains(generatedPaths, path => Path.GetExtension(path) == ".ass" && File.Exists(path));
        Assert.Contains(generatedPaths, path => Path.GetExtension(path) == ".srt" && File.Exists(path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_WhenTheSourceFileIsCleaned_RecordsTheCleanedFile(bool isOcrOutput)
    {
        var sourceSubtitlePath = Path.Combine(_tempDirectory, "movie-62.en.srt");
        await File.WriteAllTextAsync(
            sourceSubtitlePath,
            string.Join('\n', Enumerable.Range(1, 60).Select(index =>
                $"{index}\n00:{index:00}:00,000 --> 00:{index:00}:02,000\n" +
                (index == 30 ? "m 0 0 l 150 0 150 1 0 1\n" : $"This is line number {index}.\n"))));
        var originalLength = new FileInfo(sourceSubtitlePath).Length;

        var movie = CreateMovie(62);
        movie.Path = _tempDirectory;
        if (isOcrOutput)
        {
            movie.EmbeddedSubtitles.Add(new EmbeddedSubtitle
            {
                MovieId = movie.Id,
                StreamIndex = 1,
                Language = "eng",
                CodecName = "hdmv_pgs_subtitle",
                OcrStatus = SubtitleOcrStatus.Succeeded,
                OcrExtractedPath = sourceSubtitlePath
            });
        }

        var request = new TranslationRequest
        {
            MediaId = movie.Id,
            Title = movie.Title,
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            WorkloadItemKey = "library:Movie:62",
            Status = TranslationStatus.Pending,
            SubtitleToTranslate = sourceSubtitlePath,
            SourceSubtitleFormat = ".srt",
            SubtitleOutputMode = "match-source",
            RequiredOutputFormats = ".srt",
            IsActive = true
        };

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var settingServiceMock = new Mock<ISettingService>();
        settingServiceMock
            .Setup(service => service.GetSettings(It.IsAny<IEnumerable<string>>()))
            .ReturnsAsync((IEnumerable<string> keys) =>
            {
                var settings = keys.ToDictionary(key => key, _ => string.Empty);
                settings[SettingKeys.Translation.ServiceType] = "mock";
                settings[SettingKeys.Translation.FixOverlappingSubtitles] = "false";
                settings[SettingKeys.Translation.StripSubtitleFormatting] = "false";
                settings[SettingKeys.Translation.AddTranslatorInfo] = "false";
                settings[SettingKeys.SubtitleValidation.ValidateSubtitles] = "false";
                settings[SettingKeys.Translation.AiContextPromptEnabled] = "false";
                settings[SettingKeys.Translation.UseBatchTranslation] = "false";
                settings[SettingKeys.Translation.RemoveLanguageTag] = "true";
                settings[SettingKeys.Translation.UseSubtitleTagging] = "true";
                settings[SettingKeys.Translation.SubtitleTag] = "lingarr";
                settings[SettingKeys.Translation.SubtitleTagShort] = "-ai-";
                settings[SettingKeys.Translation.SubtitleOutputMode] = "match-source";
                settings[SettingKeys.Translation.MaxBatchSplitAttempts] = "3";
                settings[SettingKeys.Translation.BatchRetryMode] = "deferred";
                settings[SettingKeys.Translation.RepairContextRadius] = "10";
                settings[SettingKeys.Translation.RepairMaxRetries] = "1";
                settings[SettingKeys.Translation.StripAssDrawingCommands] = "true";
                settings[SettingKeys.Translation.CleanSourceAssDrawings] = "true";
                settings[SettingKeys.Translation.BatchContextEnabled] = "false";
                return settings;
            });

        var subtitleService = new SubtitleService(NullLogger<SubtitleService>.Instance);
        var translationServiceMock = new Mock<ITranslationService>();
        translationServiceMock
            .Setup(service => service.TranslateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync("Czesc");

        var translationServiceFactoryMock = new Mock<ITranslationServiceFactory>();
        translationServiceFactoryMock
            .Setup(factory => factory.CreateTranslationService("mock"))
            .Returns(translationServiceMock.Object);

        var translationRequestServiceMock = new Mock<ITranslationRequestService>();
        translationRequestServiceMock
            .Setup(service => service.UpdateTranslationRequest(
                It.IsAny<TranslationRequest>(),
                It.IsAny<TranslationStatus>(),
                It.IsAny<string?>()))
            .ReturnsAsync((TranslationRequest value, TranslationStatus status, string? _) =>
            {
                value.Status = status;
                value.IsActive = status == TranslationStatus.InProgress;
                return value;
            });
        translationRequestServiceMock
            .Setup(service => service.UpdateActiveCount())
            .ReturnsAsync(0);

        var cancellationServiceMock = new Mock<ITranslationCancellationService>();
        cancellationServiceMock
            .Setup(service => service.RegisterJob(It.IsAny<int>()))
            .Returns(CancellationToken.None);

        var progressServiceMock = new Mock<IProgressService>();
        progressServiceMock
            .Setup(service => service.Emit(It.IsAny<TranslationRequest>(), It.IsAny<int>()))
            .Returns(Task.CompletedTask);

        var mediaStateServiceMock = new Mock<IMediaStateService>();
        mediaStateServiceMock
            .Setup(service => service.UpdateStateAsync(It.IsAny<Lingarr.Core.Interfaces.IMedia>(), It.IsAny<MediaType>(), It.IsAny<bool>()))
            .ReturnsAsync(TranslationState.Complete);

        var statisticsServiceMock = new Mock<IStatisticsService>();
        statisticsServiceMock
            .Setup(service => service.UpdateTranslationStatisticsFromSubtitles(
                It.IsAny<TranslationRequest>(),
                It.IsAny<string>(),
                It.IsAny<List<SubtitleItem>>()))
            .ReturnsAsync(0);

        var sourceSnapshotServiceMock = new Mock<ISourceSubtitleSnapshotService>();
        sourceSnapshotServiceMock
            .Setup(service => service.CreateExternalSnapshot(It.IsAny<string>(), It.IsAny<string>()))
            .Returns((string path, string _) => new SourceSubtitleSnapshot
            {
                Version = SourceSubtitleSnapshot.CurrentVersion,
                SourceType = SourceSubtitleSnapshot.ExternalType,
                SourceLanguage = "en",
                Identity = "external",
                Fingerprint = $"size:{new FileInfo(path).Length}",
                FileSizeBytes = 1
            });
        sourceSnapshotServiceMock
            .Setup(service => service.CreateEmbeddedSnapshot(It.IsAny<EmbeddedSubtitle>(), It.IsAny<string>()))
            .Returns((EmbeddedSubtitle track, string _) => new SourceSubtitleSnapshot
            {
                Version = SourceSubtitleSnapshot.CurrentVersion,
                SourceType = SourceSubtitleSnapshot.EmbeddedType,
                SourceLanguage = "en",
                Identity = "embedded",
                Fingerprint = $"size:{new FileInfo(track.OcrExtractedPath!).Length}",
                StreamIndex = track.StreamIndex
            });
        var sourceSubtitleResolverMock = new Mock<ISourceSubtitleResolver>();
        SetupPreparedTranslationSource(sourceSubtitleResolverMock);
        sourceSubtitleResolverMock
            .Setup(service => service.ResolveReadableSourcePathAsync(
                It.IsAny<TranslationRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((TranslationRequest value, CancellationToken _) => value.SubtitleToTranslate);

        var job = new TranslationJob(
            NullLogger<TranslationJob>.Instance,
            settingServiceMock.Object,
            _dbContext,
            progressServiceMock.Object,
            subtitleService,
            Mock.Of<IScheduleService>(),
            statisticsServiceMock.Object,
            translationServiceFactoryMock.Object,
            translationRequestServiceMock.Object,
            Mock.Of<IBatchFallbackService>(),
            Mock.Of<ISubtitleExtractionService>(),
            cancellationServiceMock.Object,
            mediaStateServiceMock.Object,
            Mock.Of<ICustomMediaStateService>(),
            Mock.Of<IDeferredRepairService>(),
            Mock.Of<IDashboardService>(),
            sourceSnapshotServiceMock.Object,
            sourceSubtitleResolverMock.Object,
            _embeddedSubtitleCacheService,
            Mock.Of<IUploadWorkspaceService>());

        await job.ExecuteAsync(request.Id, CancellationToken.None);

        var updatedRequest = await _dbContext.TranslationRequests.SingleAsync(item => item.Id == request.Id);
        var cleanedLength = new FileInfo(sourceSubtitlePath).Length;

        Assert.NotEqual(originalLength, cleanedLength);
        Assert.Equal($"size:{cleanedLength}", updatedRequest.SourceSnapshotFingerprint);
        Assert.Equal(
            isOcrOutput ? SourceSubtitleSnapshot.EmbeddedType : SourceSubtitleSnapshot.ExternalType,
            updatedRequest.SourceSnapshotType);
        Assert.Equal(TranslationStatus.Completed, updatedRequest.Status);
    }

    [Fact]
    public async Task ExecuteAsync_WhenLaterOutputFormatFails_CleansPreviouslyStagedArtifacts()
    {
        var sourceSubtitlePath = Path.Combine(_tempDirectory, "partial-output.en.ass");
        await File.WriteAllTextAsync(sourceSubtitlePath, "source");

        var movie = CreateMovie(61);
        movie.Path = _tempDirectory;
        var request = new TranslationRequest
        {
            MediaId = movie.Id,
            Title = movie.Title,
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.Pending,
            SubtitleToTranslate = sourceSubtitlePath,
            SourceSubtitleFormat = ".ass",
            SubtitleOutputMode = "match-source",
            RequiredOutputFormats = ".ass",
            IsActive = true
        };

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var quarantineRoot = Path.Combine(_tempDirectory, "quarantine");
        var previousQuarantineRoot = Environment.GetEnvironmentVariable("LINGARR_TRANSLATION_QUARANTINE_PATH");
        Environment.SetEnvironmentVariable("LINGARR_TRANSLATION_QUARANTINE_PATH", quarantineRoot);

        var assFinalPath = Path.Combine(_tempDirectory, "partial-output.pl.lingarr.ass");
        var srtFinalPath = Path.Combine(_tempDirectory, "partial-output.pl.lingarr.srt");
        var subtitleServiceMock = new Mock<ISubtitleService>();
        subtitleServiceMock
            .Setup(service => service.ReadSubtitles(sourceSubtitlePath))
            .ReturnsAsync(BuildSubtitleItems(50));
        subtitleServiceMock
            .Setup(service => service.CreateFallbackPaths(
                sourceSubtitlePath,
                "pl",
                "lingarr",
                "-ai-",
                ".ass",
                null))
            .Returns([assFinalPath]);
        subtitleServiceMock
            .Setup(service => service.CreateFallbackPaths(
                sourceSubtitlePath,
                "pl",
                "lingarr",
                "-ai-",
                ".srt",
                null))
            .Returns([srtFinalPath]);
        subtitleServiceMock
            .Setup(service => service.WriteSubtitles(
                It.IsAny<string>(),
                It.IsAny<List<SubtitleItem>>(),
                It.IsAny<bool>()))
            .Returns(async (string path, List<SubtitleItem> _, bool _) =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await File.WriteAllTextAsync(path, "partial output");
                if (string.Equals(Path.GetExtension(path), ".srt", StringComparison.OrdinalIgnoreCase))
                {
                    throw new IOException("forced later-format write failure");
                }
            });

        var translationServiceMock = new Mock<ITranslationService>();
        translationServiceMock
            .Setup(service => service.TranslateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync("Czesc");

        var job = BuildExecutableJob(
            subtitleServiceMock.Object,
            Mock.Of<ISubtitleExtractionService>(),
            translationServiceMock.Object,
            CreatePassingQualityValidator().Object,
            new Dictionary<string, string>
            {
                [SettingKeys.Translation.SubtitleOutputMode] = "both"
            });

        try
        {
            await Assert.ThrowsAsync<IOException>(() => job.ExecuteAsync(request.Id, CancellationToken.None));

            Assert.False(File.Exists(assFinalPath));
            Assert.False(File.Exists(srtFinalPath));
            Assert.False(
                Directory.Exists(quarantineRoot) &&
                Directory.EnumerateFiles(quarantineRoot, "*", SearchOption.AllDirectories).Any());
            Assert.Empty(
                Directory.EnumerateFiles(_tempDirectory, "*lingarr-publish-*.tmp", SearchOption.AllDirectories));
        }
        finally
        {
            Environment.SetEnvironmentVariable("LINGARR_TRANSLATION_QUARANTINE_PATH", previousQuarantineRoot);
        }
    }

    [Fact]
    public async Task ExecuteAsync_WhenPublicationFailsAfterFirstSidecarMove_RestoresEarlierOutput()
    {
        var sourceSubtitlePath = Path.Combine(_tempDirectory, "publication-race.en.ass");
        await File.WriteAllTextAsync(sourceSubtitlePath, BuildSrtContent(50));

        var movie = CreateMovie(62);
        movie.Path = _tempDirectory;
        var request = new TranslationRequest
        {
            MediaId = movie.Id,
            Title = movie.Title,
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.Pending,
            SubtitleToTranslate = sourceSubtitlePath,
            SourceSubtitleFormat = ".ass",
            SubtitleOutputMode = "both",
            RequiredOutputFormats = ".ass,.srt",
            IsActive = true
        };

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var quarantineRoot = Path.Combine(_tempDirectory, "publication-quarantine");
        var previousQuarantineRoot = Environment.GetEnvironmentVariable("LINGARR_TRANSLATION_QUARANTINE_PATH");
        Environment.SetEnvironmentVariable("LINGARR_TRANSLATION_QUARANTINE_PATH", quarantineRoot);

        var firstFinalPath = Path.Combine(_tempDirectory, "publication-race.pl.lingarr.ass");
        var blockedFinalPath = Path.Combine(_tempDirectory, "blocked-publication-output");
        Directory.CreateDirectory(blockedFinalPath);

        var subtitleServiceMock = new Mock<ISubtitleService>();
        subtitleServiceMock
            .Setup(service => service.ReadSubtitles(sourceSubtitlePath))
            .ReturnsAsync(BuildSubtitleItems(50));
        subtitleServiceMock
            .Setup(service => service.CreateFallbackPaths(
                sourceSubtitlePath,
                "pl",
                "lingarr",
                "-ai-",
                ".ass",
                null))
            .Returns([firstFinalPath]);
        subtitleServiceMock
            .Setup(service => service.CreateFallbackPaths(
                sourceSubtitlePath,
                "pl",
                "lingarr",
                "-ai-",
                ".srt",
                null))
            .Returns([blockedFinalPath]);
        subtitleServiceMock
            .Setup(service => service.WriteSubtitles(
                It.IsAny<string>(),
                It.IsAny<List<SubtitleItem>>(),
                It.IsAny<bool>()))
            .Returns(async (string path, List<SubtitleItem> _, bool _) =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await File.WriteAllTextAsync(path, "staged publication output");
            });

        var translationServiceMock = new Mock<ITranslationService>();
        translationServiceMock
            .Setup(service => service.TranslateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync("Czesc");

        var job = BuildExecutableJob(
            subtitleServiceMock.Object,
            Mock.Of<ISubtitleExtractionService>(),
            translationServiceMock.Object,
            CreatePassingQualityValidator().Object,
            new Dictionary<string, string>
            {
                [SettingKeys.Translation.SubtitleOutputMode] = "both"
            });

        try
        {
            var publicationException = await Assert.ThrowsAnyAsync<Exception>(
                () => job.ExecuteAsync(request.Id, CancellationToken.None));
            Assert.True(
                publicationException is IOException or UnauthorizedAccessException,
                $"Unexpected publication exception: {publicationException.GetType().Name}");

            var persistedRequest = await _dbContext.TranslationRequests
                .AsNoTracking()
                .SingleAsync(item => item.Id == request.Id);
            Assert.Equal(TranslationStatus.Failed, persistedRequest.Status);
            Assert.False(File.Exists(firstFinalPath));
            Assert.True(Directory.Exists(blockedFinalPath));
            Assert.Empty(
                Directory.EnumerateFiles(_tempDirectory, "*lingarr-rollback-*.bak", SearchOption.AllDirectories));
            Assert.Empty(
                Directory.EnumerateFiles(_tempDirectory, "*lingarr-publish-*.tmp", SearchOption.AllDirectories));
        }
        finally
        {
            Environment.SetEnvironmentVariable("LINGARR_TRANSLATION_QUARANTINE_PATH", previousQuarantineRoot);
        }
    }

    [Fact]
    public async Task ExecuteAsync_WhenQualityGateRejectsOutput_QuarantinesOutputAndFailsRequest()
    {
        var sourceSubtitlePath = Path.Combine(_tempDirectory, "cars.en.srt");
        await File.WriteAllTextAsync(
            sourceSubtitlePath,
            string.Join(
                Environment.NewLine + Environment.NewLine,
                Enumerable.Range(1, SubtitleExtractionService.MinimumDialogueEntries).Select(index =>
                {
                    var start = TimeSpan.FromSeconds(index);
                    var end = TimeSpan.FromSeconds(index + 1);
                    return $"{index}{Environment.NewLine}{start:hh\\:mm\\:ss},000 --> {end:hh\\:mm\\:ss},000{Environment.NewLine}English source line number {index}";
                })));

        var movie = CreateMovie(7);
        movie.Path = _tempDirectory;
        var request = new TranslationRequest
        {
            MediaId = movie.Id,
            Title = movie.Title,
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            WorkloadItemKey = "library:Movie:7",
            Status = TranslationStatus.Pending,
            SubtitleToTranslate = sourceSubtitlePath,
            SourceSubtitleFormat = ".srt",
            SubtitleOutputMode = "match-source",
            RequiredOutputFormats = ".srt",
            IsActive = true
        };

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var quarantineRoot = Path.Combine(_tempDirectory, "quarantine");
        var previousQuarantineRoot = Environment.GetEnvironmentVariable("LINGARR_TRANSLATION_QUARANTINE_PATH");
        Environment.SetEnvironmentVariable("LINGARR_TRANSLATION_QUARANTINE_PATH", quarantineRoot);

        try
        {
            var settingServiceMock = new Mock<ISettingService>();
            settingServiceMock
                .Setup(service => service.GetSettings(It.IsAny<IEnumerable<string>>()))
                .ReturnsAsync((IEnumerable<string> keys) =>
                {
                    var settings = keys.ToDictionary(key => key, _ => string.Empty);
                    settings[SettingKeys.Translation.ServiceType] = "mock";
                    settings[SettingKeys.Translation.FixOverlappingSubtitles] = "false";
                    settings[SettingKeys.Translation.StripSubtitleFormatting] = "false";
                    settings[SettingKeys.Translation.AddTranslatorInfo] = "false";
                    settings[SettingKeys.SubtitleValidation.ValidateSubtitles] = "false";
                    settings[SettingKeys.Translation.AiContextPromptEnabled] = "false";
                    settings[SettingKeys.Translation.UseBatchTranslation] = "false";
                    settings[SettingKeys.Translation.RemoveLanguageTag] = "false";
                    settings[SettingKeys.Translation.UseSubtitleTagging] = "true";
                    settings[SettingKeys.Translation.SubtitleTag] = "lingarr";
                    settings[SettingKeys.Translation.SubtitleTagShort] = "-ai-";
                    settings[SettingKeys.Translation.SubtitleOutputMode] = "match-source";
                    settings[SettingKeys.Translation.MaxBatchSplitAttempts] = "3";
                    settings[SettingKeys.Translation.BatchRetryMode] = "deferred";
                    settings[SettingKeys.Translation.RepairContextRadius] = "10";
                    settings[SettingKeys.Translation.RepairMaxRetries] = "1";
                    settings[SettingKeys.Translation.StripAssDrawingCommands] = "false";
                    settings[SettingKeys.Translation.CleanSourceAssDrawings] = "false";
                    settings[SettingKeys.Translation.BatchContextEnabled] = "false";
                    settings[SettingKeys.Translation.EnablePostTranslationQualityGate] = "true";
                    return settings;
                });
            settingServiceMock
                .Setup(service => service.GetSetting(SettingKeys.Translation.EnablePostTranslationQualityGate))
                .ReturnsAsync("true");

            var subtitleService = new SubtitleService(NullLogger<SubtitleService>.Instance);
            var translationServiceMock = new Mock<ITranslationService>();
            translationServiceMock
                .Setup(service => service.TranslateAsync(
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<List<string>?>(),
                    It.IsAny<List<string>?>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync((string text, string _, string _, List<string>? _, List<string>? _, CancellationToken _) =>
                    $"Przetlumaczona linia {text.Split(' ').Last()}");

            var translationServiceFactoryMock = new Mock<ITranslationServiceFactory>();
            translationServiceFactoryMock
                .Setup(factory => factory.CreateTranslationService("mock"))
                .Returns(translationServiceMock.Object);

            var translationRequestServiceMock = new Mock<ITranslationRequestService>();
            translationRequestServiceMock
                .Setup(service => service.UpdateTranslationRequest(
                    It.IsAny<TranslationRequest>(),
                    It.IsAny<TranslationStatus>(),
                    It.IsAny<string?>()))
                .ReturnsAsync((TranslationRequest value, TranslationStatus status, string? _) =>
                {
                    value.Status = status;
                    value.IsActive = null;
                    return value;
                });
            translationRequestServiceMock
                .Setup(service => service.ClearMediaHash(It.IsAny<TranslationRequest>()))
                .Returns(Task.CompletedTask);
            translationRequestServiceMock
                .Setup(service => service.UpdateActiveCount())
                .ReturnsAsync(0);

            var cancellationServiceMock = new Mock<ITranslationCancellationService>();
            cancellationServiceMock
                .Setup(service => service.RegisterJob(It.IsAny<int>()))
                .Returns(CancellationToken.None);

            var progressServiceMock = new Mock<IProgressService>();
            progressServiceMock
                .Setup(service => service.Emit(It.IsAny<TranslationRequest>(), It.IsAny<int>()))
                .Returns(Task.CompletedTask);

            var mediaStateServiceMock = new Mock<IMediaStateService>();
            mediaStateServiceMock
                .Setup(service => service.UpdateStateAsync(It.IsAny<Lingarr.Core.Interfaces.IMedia>(), It.IsAny<MediaType>(), It.IsAny<bool>()))
                .ReturnsAsync(TranslationState.Failed);

            var statisticsServiceMock = new Mock<IStatisticsService>();
            statisticsServiceMock
                .Setup(service => service.UpdateTranslationStatisticsFromSubtitles(
                    It.IsAny<TranslationRequest>(),
                    It.IsAny<string>(),
                    It.IsAny<List<SubtitleItem>>()))
                .ReturnsAsync(0);

            var sourceSnapshotServiceMock = new Mock<ISourceSubtitleSnapshotService>();
            sourceSnapshotServiceMock
                .Setup(service => service.CreateExternalSnapshot(It.IsAny<string>(), It.IsAny<string>()))
                .Returns(new SourceSubtitleSnapshot
                {
                    Version = SourceSubtitleSnapshot.CurrentVersion,
                    SourceType = SourceSubtitleSnapshot.ExternalType,
                    SourceLanguage = "en",
                    Identity = "external",
                    Fingerprint = "fingerprint-external",
                    FileSizeBytes = 1
                });
            var sourceSubtitleResolverMock = new Mock<ISourceSubtitleResolver>();
            SetupPreparedTranslationSource(sourceSubtitleResolverMock);
            sourceSubtitleResolverMock
                .Setup(service => service.ResolveReadableSourcePathAsync(
                    It.IsAny<TranslationRequest>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync((TranslationRequest value, CancellationToken _) => value.SubtitleToTranslate);

            var diagnosticsService = new TranslationDiagnosticsService(
                _dbContext,
                NullLogger<TranslationDiagnosticsService>.Instance);
            var qualityServiceMock = new Mock<ISubtitleQualityValidatorService>();
            qualityServiceMock
                .Setup(service => service.ValidateAsync(
                    It.IsAny<SubtitleQualityValidationRequest>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(new SubtitleQualityValidationResult
                {
                    IsValid = false,
                    Summary = "Target has significantly fewer entries than the source.",
                    SourceEntryCount = SubtitleExtractionService.MinimumDialogueEntries,
                    TargetEntryCount = SubtitleExtractionService.MinimumDialogueEntries - 20,
                    MinimumTargetEntryCount = SubtitleExtractionService.MinimumDialogueEntries - 10,
                    IssueTypes = [SubtitleQualityIssueCodes.TooShort],
                    SampleLines = ["1: English source line 1"]
                });
            var job = new TranslationJob(
                NullLogger<TranslationJob>.Instance,
                settingServiceMock.Object,
                _dbContext,
                progressServiceMock.Object,
                subtitleService,
                Mock.Of<IScheduleService>(),
                statisticsServiceMock.Object,
                translationServiceFactoryMock.Object,
                translationRequestServiceMock.Object,
                Mock.Of<IBatchFallbackService>(),
                Mock.Of<ISubtitleExtractionService>(),
                cancellationServiceMock.Object,
                mediaStateServiceMock.Object,
                Mock.Of<ICustomMediaStateService>(),
                Mock.Of<IDeferredRepairService>(),
                Mock.Of<IDashboardService>(),
                sourceSnapshotServiceMock.Object,
                sourceSubtitleResolverMock.Object,
                _embeddedSubtitleCacheService,
                Mock.Of<IUploadWorkspaceService>(),
                null,
                null,
                qualityServiceMock.Object,
                diagnosticsService);

            await Assert.ThrowsAsync<TranslationException>(() => job.ExecuteAsync(request.Id, CancellationToken.None));

            var finalPath = Path.Combine(_tempDirectory, "cars.pl.lingarr.srt");
            var updatedRequest = await _dbContext.TranslationRequests.SingleAsync(item => item.Id == request.Id);
            var diagnostic = await _dbContext.TranslationDiagnosticEvents.SingleAsync();

            Assert.Equal(TranslationStatus.Failed, updatedRequest.Status);
            Assert.False(File.Exists(finalPath));
            Assert.NotNull(diagnostic.QuarantinePath);
            Assert.True(File.Exists(diagnostic.QuarantinePath));
            Assert.Equal(SubtitleQualityIssueCodes.TooShort, diagnostic.ReasonCode);
        }
        finally
        {
            Environment.SetEnvironmentVariable("LINGARR_TRANSLATION_QUARANTINE_PATH", previousQuarantineRoot);
        }
    }

    [Fact]
    public async Task ExecuteAsync_WhenSelectedAssSourceHasNoDialogues_FallsBackToDifferentEmbeddedTextStream()
    {
        var sourceSubtitlePath = Path.Combine(_tempDirectory, "empty-source.eng.ass");
        var fallbackSubtitlePath = Path.Combine(_tempDirectory, "fallback-source.eng.srt");
        await File.WriteAllTextAsync(sourceSubtitlePath, "[Events]");
        await File.WriteAllTextAsync(fallbackSubtitlePath, "1\n00:00:01,000 --> 00:00:02,000\nHello\n");

        var movie = CreateMovie(8);
        movie.EmbeddedSubtitles.Add(new EmbeddedSubtitle
        {
            MovieId = movie.Id,
            StreamIndex = 2,
            Language = "eng",
            CodecName = "ass",
            IsTextBased = true,
            IsExtracted = true,
            ExtractedPath = sourceSubtitlePath
        });
        movie.EmbeddedSubtitles.Add(new EmbeddedSubtitle
        {
            MovieId = movie.Id,
            StreamIndex = 3,
            Language = "eng",
            CodecName = "subrip",
            IsTextBased = true,
            IsExtracted = true,
            ExtractedPath = fallbackSubtitlePath
        });

        var request = new TranslationRequest
        {
            MediaId = movie.Id,
            Title = movie.Title,
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            WorkloadKind = TranslationWorkloadKind.CustomSource,
            Status = TranslationStatus.Pending,
            SubtitleToTranslate = sourceSubtitlePath,
            SourceSnapshotStreamIndex = 2
        };

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var subtitleServiceMock = new Mock<ISubtitleService>();
        subtitleServiceMock
            .Setup(service => service.ReadSubtitles(sourceSubtitlePath))
            .ThrowsAsync(new ArgumentException("No valid subtitles found in SSA format"));
        subtitleServiceMock
            .Setup(service => service.ReadSubtitles(fallbackSubtitlePath))
            .ReturnsAsync(BuildSubtitleItems(50));

        List<int>? excludedStreams = null;
        var extractionServiceMock = new Mock<ISubtitleExtractionService>();
        extractionServiceMock
            .Setup(service => service.TryExtractEmbeddedSubtitleForRequestAsync(
                movie.Id,
                MediaType.Movie,
                "en",
                It.IsAny<List<int>?>(),
                It.IsAny<int?>()))
            .Callback((int _, MediaType _, string _, List<int>? excluded, int? _) =>
            {
                excludedStreams = excluded?.ToList();
            })
            .ReturnsAsync(fallbackSubtitlePath);

        var translationServiceMock = new Mock<ITranslationService>();
        translationServiceMock
            .Setup(service => service.TranslateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TranslationException("forced-test-failure-after-fallback"));

        var job = BuildExecutableJob(
            subtitleServiceMock.Object,
            extractionServiceMock.Object,
            translationServiceMock.Object);

        await Assert.ThrowsAsync<MissingTranslationException>(() => job.ExecuteAsync(request.Id, CancellationToken.None));

        Assert.NotNull(excludedStreams);
        Assert.Contains(2, excludedStreams!);
        Assert.Equal(fallbackSubtitlePath, request.SubtitleToTranslate);
    }

    [Fact]
    public async Task ExecuteAsync_UsesPreparedForcedDialogueCountAndExactStreamSnapshot()
    {
        var sourceSubtitlePath = Path.Combine(_tempDirectory, "movie-82.eng.srt");
        await File.WriteAllTextAsync(sourceSubtitlePath, BuildSrtContent(284));

        var movie = CreateMovie(82);
        movie.Path = _tempDirectory;
        movie.EmbeddedSubtitles.Add(new EmbeddedSubtitle
        {
            MovieId = movie.Id,
            StreamIndex = 1,
            Language = "eng",
            Title = "English",
            CodecName = "subrip",
            IsTextBased = true,
            IsForced = true,
            IsExtracted = true,
            ExtractedPath = sourceSubtitlePath
        });

        var request = new TranslationRequest
        {
            MediaId = movie.Id,
            Title = movie.Title,
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.Pending,
            SubtitleToTranslate = sourceSubtitlePath
        };

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var translationServiceMock = new Mock<ITranslationService>();
        translationServiceMock
            .Setup(service => service.TranslateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((string text, string _, string _, List<string>? _, List<string>? _, CancellationToken _) => text);

        var resolverMock = new Mock<ISourceSubtitleResolver>();
        resolverMock
            .Setup(service => service.PrepareTranslationSourceAsync(
                It.IsAny<TranslationRequest>(),
                It.IsAny<TranslationSourcePreparationOptions>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((TranslationRequest _, TranslationSourcePreparationOptions _, CancellationToken _) =>
                new PreparedTranslationSource(sourceSubtitlePath, movie.EmbeddedSubtitles.Single(), 284, false));

        var job = BuildExecutableJob(
            new SubtitleService(NullLogger<SubtitleService>.Instance),
            Mock.Of<ISubtitleExtractionService>(),
            translationServiceMock.Object,
            sourceSubtitleResolverOverride: resolverMock.Object);

        await job.ExecuteAsync(request.Id, CancellationToken.None);

        var updatedRequest = await _dbContext.TranslationRequests.SingleAsync(item => item.Id == request.Id);
        Assert.Equal(284, updatedRequest.SourceSubtitleEntryCount);
        Assert.Equal(SubtitleLanguageHelper.TypeForcedDialogue, updatedRequest.SourceSubtitleType);
        Assert.Equal("English", updatedRequest.SelectedStreamTitle);
        Assert.Equal(1, updatedRequest.SourceSnapshotStreamIndex);
    }

    [Fact]
    public async Task ExecuteAsync_PreservesExplicitExternalPreparationWithoutGuessingEmbeddedMetadata()
    {
        var sourceSubtitlePath = Path.Combine(_tempDirectory, "external-eng.srt");
        await File.WriteAllTextAsync(sourceSubtitlePath, BuildSrtContent(50));

        var movie = CreateMovie(83);
        movie.Path = _tempDirectory;
        movie.EmbeddedSubtitles.Add(new EmbeddedSubtitle
        {
            MovieId = movie.Id,
            StreamIndex = 0,
            Language = "por",
            Title = "Portuguese",
            CodecName = "subrip",
            IsTextBased = true,
            IsForced = true,
            IsExtracted = true,
            ExtractedPath = Path.Combine(_tempDirectory, "unrelated-portuguese.srt")
        });

        var request = new TranslationRequest
        {
            MediaId = movie.Id,
            Title = movie.Title,
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.Pending,
            SubtitleToTranslate = sourceSubtitlePath,
            SelectedStreamTitle = "Stale Portuguese",
            IsForcedSubtitle = true
        };

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var translationServiceMock = new Mock<ITranslationService>();
        translationServiceMock
            .Setup(service => service.TranslateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((string text, string _, string _, List<string>? _, List<string>? _, CancellationToken _) => text);

        var resolverMock = new Mock<ISourceSubtitleResolver>();
        resolverMock
            .Setup(service => service.PrepareTranslationSourceAsync(
                It.IsAny<TranslationRequest>(),
                It.IsAny<TranslationSourcePreparationOptions>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PreparedTranslationSource(sourceSubtitlePath, null, 50, false));

        var job = BuildExecutableJob(
            new SubtitleService(NullLogger<SubtitleService>.Instance),
            Mock.Of<ISubtitleExtractionService>(),
            translationServiceMock.Object,
            sourceSubtitleResolverOverride: resolverMock.Object);

        await job.ExecuteAsync(request.Id, CancellationToken.None);

        var updatedRequest = await _dbContext.TranslationRequests.SingleAsync(item => item.Id == request.Id);
        Assert.Equal(50, updatedRequest.SourceSubtitleEntryCount);
        Assert.Equal(SourceSubtitleSnapshot.ExternalType, updatedRequest.SourceSnapshotType);
        Assert.Null(updatedRequest.SourceSnapshotStreamIndex);
        Assert.Null(updatedRequest.SelectedStreamTitle);
        Assert.False(updatedRequest.IsForcedSubtitle);
    }

    [Fact]
    public async Task ExecuteAsync_WhenFirstFinalPublishPathFails_TriesNextFallbackPath()
    {
        var sourceSubtitlePath = Path.Combine(_tempDirectory, "source.en.srt");
        await File.WriteAllTextAsync(sourceSubtitlePath, "1\n00:00:01,000 --> 00:00:02,000\nHello\n");

        var movie = CreateMovie(9);
        movie.Path = _tempDirectory;
        var request = new TranslationRequest
        {
            MediaId = movie.Id,
            Title = movie.Title,
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.Pending,
            SubtitleToTranslate = sourceSubtitlePath,
            SourceSubtitleFormat = ".srt",
            SubtitleOutputMode = "match-source",
            RequiredOutputFormats = ".srt",
            IsActive = true
        };

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var badFinalPath = Path.Combine(_tempDirectory, new string('a', 300), "source.pl.lingarr.srt");
        var goodFinalPath = Path.Combine(_tempDirectory, "source.pl.ai.srt");

        var subtitleServiceMock = new Mock<ISubtitleService>();
        subtitleServiceMock
            .Setup(service => service.ReadSubtitles(sourceSubtitlePath))
            .ReturnsAsync(BuildSubtitleItems(50));
        subtitleServiceMock
            .Setup(service => service.WriteSubtitles(
                It.IsAny<string>(),
                It.IsAny<List<SubtitleItem>>(),
                It.IsAny<bool>()))
            .Returns((string path, List<SubtitleItem> subtitles, bool _) =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                return File.WriteAllTextAsync(path, string.Join(Environment.NewLine, subtitles.SelectMany(item => item.TranslatedLines)));
            });
        subtitleServiceMock
            .Setup(service => service.CreateFallbackPaths(
                sourceSubtitlePath,
                "pl",
                "lingarr",
                "-ai-",
                ".srt",
                null))
            .Returns([badFinalPath, goodFinalPath]);

        var translationServiceMock = new Mock<ITranslationService>();
        translationServiceMock
            .Setup(service => service.TranslateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync("Czesc");

        var qualityServiceMock = new Mock<ISubtitleQualityValidatorService>();
        qualityServiceMock
            .Setup(service => service.ValidateAsync(
                It.IsAny<SubtitleQualityValidationRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SubtitleQualityValidationResult
            {
                IsValid = true,
                Summary = "ok",
                SourceEntryCount = 50,
                TargetEntryCount = 50,
                MinimumTargetEntryCount = 45
            });

        var job = BuildExecutableJob(
            subtitleServiceMock.Object,
            Mock.Of<ISubtitleExtractionService>(),
            translationServiceMock.Object,
            qualityServiceMock.Object);

        await job.ExecuteAsync(request.Id, CancellationToken.None);

        var updatedRequest = await _dbContext.TranslationRequests.SingleAsync(item => item.Id == request.Id);
        Assert.Equal(TranslationStatus.Completed, updatedRequest.Status);
        Assert.Equal(goodFinalPath, updatedRequest.TranslatedSubtitle);
        Assert.True(File.Exists(goodFinalPath));
    }

    [Fact]
    public async Task ExecuteAsync_WithForcedDialogueSource_DoesNotRequestForcedOutputCaption()
    {
        var sourceSubtitlePath = Path.Combine(_tempDirectory, "source.en.srt");
        await File.WriteAllTextAsync(sourceSubtitlePath, "1\n00:00:01,000 --> 00:00:02,000\nHello\n");

        var movie = CreateMovie(90);
        movie.Path = _tempDirectory;
        var request = new TranslationRequest
        {
            MediaId = movie.Id,
            Title = movie.Title,
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.Pending,
            SubtitleToTranslate = sourceSubtitlePath,
            SourceSubtitleFormat = ".srt",
            SubtitleOutputMode = "match-source",
            RequiredOutputFormats = ".srt",
            SourceSubtitleType = SubtitleLanguageHelper.TypeForcedDialogue,
            IsForcedSubtitle = true,
            IsActive = true
        };

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var finalPath = Path.Combine(_tempDirectory, "source.pl.-ai-.srt");
        var forcedPath = Path.Combine(_tempDirectory, "source.pl.forced.-ai-.srt");

        var subtitleServiceMock = new Mock<ISubtitleService>();
        subtitleServiceMock
            .Setup(service => service.ReadSubtitles(sourceSubtitlePath))
            .ReturnsAsync(BuildSubtitleItems(50));
        subtitleServiceMock
            .Setup(service => service.WriteSubtitles(
                It.IsAny<string>(),
                It.IsAny<List<SubtitleItem>>(),
                It.IsAny<bool>()))
            .Returns((string path, List<SubtitleItem> subtitles, bool _) =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                return File.WriteAllTextAsync(path, string.Join(Environment.NewLine, subtitles.SelectMany(item => item.TranslatedLines)));
            });
        subtitleServiceMock
            .Setup(service => service.CreateFallbackPaths(
                sourceSubtitlePath,
                "pl",
                "lingarr",
                "-ai-",
                ".srt",
                null))
            .Returns([finalPath]);
        subtitleServiceMock
            .Setup(service => service.CreateFallbackPaths(
                sourceSubtitlePath,
                "pl",
                "lingarr",
                "-ai-",
                ".srt",
                "forced"))
            .Returns([forcedPath]);

        var translationServiceMock = new Mock<ITranslationService>();
        translationServiceMock
            .Setup(service => service.TranslateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync("Czesc");

        var qualityServiceMock = new Mock<ISubtitleQualityValidatorService>();
        qualityServiceMock
            .Setup(service => service.ValidateAsync(
                It.IsAny<SubtitleQualityValidationRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SubtitleQualityValidationResult
            {
                IsValid = true,
                Summary = "ok",
                SourceEntryCount = 50,
                TargetEntryCount = 50,
                MinimumTargetEntryCount = 45
            });

        var job = BuildExecutableJob(
            subtitleServiceMock.Object,
            Mock.Of<ISubtitleExtractionService>(),
            translationServiceMock.Object,
            qualityServiceMock.Object);

        await job.ExecuteAsync(request.Id, CancellationToken.None);

        var updatedRequest = await _dbContext.TranslationRequests.SingleAsync(item => item.Id == request.Id);
        Assert.Equal(TranslationStatus.Completed, updatedRequest.Status);
        Assert.Equal(finalPath, updatedRequest.TranslatedSubtitle);
        subtitleServiceMock.Verify(
            service => service.CreateFallbackPaths(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                "forced"),
            Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_WhenPublishingTaggedOutput_RemovesStaleTaggedFallbackSiblings()
    {
        var sourceSubtitlePath = Path.Combine(_tempDirectory, "source.en.srt");
        await File.WriteAllTextAsync(sourceSubtitlePath, "source");

        var movie = CreateMovie(10);
        movie.Path = _tempDirectory;
        var request = new TranslationRequest
        {
            MediaId = movie.Id,
            Title = movie.Title,
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.Pending,
            SubtitleToTranslate = sourceSubtitlePath,
            SourceSubtitleFormat = ".srt",
            SubtitleOutputMode = "match-source",
            RequiredOutputFormats = ".srt",
            IsActive = true
        };

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var currentTaggedPath = Path.Combine(_tempDirectory, "source.pl.-ai-.srt");
        var staleTaggedPath = Path.Combine(_tempDirectory, "source.pl.lingarr.srt");
        var untaggedPath = Path.Combine(_tempDirectory, "source.pl.srt");
        await File.WriteAllTextAsync(staleTaggedPath, "stale tagged output");
        await File.WriteAllTextAsync(untaggedPath, "manual subtitle");

        var subtitleServiceMock = new Mock<ISubtitleService>();
        subtitleServiceMock
            .Setup(service => service.ReadSubtitles(sourceSubtitlePath))
            .ReturnsAsync(BuildSubtitleItems(50));
        subtitleServiceMock
            .Setup(service => service.WriteSubtitles(
                It.IsAny<string>(),
                It.IsAny<List<SubtitleItem>>(),
                It.IsAny<bool>()))
            .Returns((string path, List<SubtitleItem> subtitles, bool _) =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                return File.WriteAllTextAsync(
                    path,
                    string.Join(Environment.NewLine, subtitles.SelectMany(item => item.TranslatedLines)));
            });
        subtitleServiceMock
            .Setup(service => service.CreateFallbackPaths(
                sourceSubtitlePath,
                "pl",
                "lingarr",
                "-ai-",
                ".srt",
                null))
            .Returns([currentTaggedPath, staleTaggedPath, untaggedPath]);

        var translationServiceMock = new Mock<ITranslationService>();
        translationServiceMock
            .Setup(service => service.TranslateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync("Czesc");

        var qualityServiceMock = new Mock<ISubtitleQualityValidatorService>();
        qualityServiceMock
            .Setup(service => service.ValidateAsync(
                It.IsAny<SubtitleQualityValidationRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SubtitleQualityValidationResult
            {
                IsValid = true,
                Summary = "ok",
                SourceEntryCount = 50,
                TargetEntryCount = 50,
                MinimumTargetEntryCount = 45
            });

        var job = BuildExecutableJob(
            subtitleServiceMock.Object,
            Mock.Of<ISubtitleExtractionService>(),
            translationServiceMock.Object,
            qualityServiceMock.Object);

        await job.ExecuteAsync(request.Id, CancellationToken.None);

        var updatedRequest = await _dbContext.TranslationRequests.SingleAsync(item => item.Id == request.Id);
        Assert.Equal(TranslationStatus.Completed, updatedRequest.Status);
        Assert.Equal(currentTaggedPath, updatedRequest.TranslatedSubtitle);
        Assert.True(File.Exists(currentTaggedPath));
        Assert.False(File.Exists(staleTaggedPath));
        Assert.True(File.Exists(untaggedPath));
    }

    [Fact]
    public async Task ExecuteAsync_WhenEmbeddedSourceMediaFileNameHasNoExtension_PreservesVideoBaseName()
    {
        var mediaBaseName = "Movie 11 [Bluray-1080p][DTS-HD MA 5.1]-FraMeSToR";
        var mediaPath = Path.Combine(_tempDirectory, mediaBaseName + ".mkv");
        await File.WriteAllTextAsync(mediaPath, string.Empty);

        var movie = CreateMovie(11);
        movie.Path = _tempDirectory;
        movie.FileName = mediaBaseName;
        _dbContext.Movies.Add(movie);
        await _dbContext.SaveChangesAsync();

        var sourceSubtitlePath = _embeddedSubtitleCacheService.GetOcrCachePath(
            movie.Id,
            MediaType.Movie,
            streamIndex: 1,
            language: "en");
        Directory.CreateDirectory(Path.GetDirectoryName(sourceSubtitlePath)!);
        await File.WriteAllTextAsync(
            sourceSubtitlePath,
            string.Join(
                Environment.NewLine + Environment.NewLine,
                Enumerable.Range(1, 50).Select(index =>
                {
                    var start = TimeSpan.FromSeconds(index);
                    var end = TimeSpan.FromSeconds(index + 1);
                    return $"{index}{Environment.NewLine}{start:hh\\:mm\\:ss},000 --> {end:hh\\:mm\\:ss},000{Environment.NewLine}Hello {index}";
                })));

        var request = new TranslationRequest
        {
            MediaId = movie.Id,
            Title = movie.Title,
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.Pending,
            SubtitleToTranslate = sourceSubtitlePath,
            SourceSubtitleFormat = ".srt",
            SubtitleOutputMode = "match-source",
            RequiredOutputFormats = ".srt",
            WorkloadKind = TranslationWorkloadKind.Library,
            IsActive = true
        };

        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var translationServiceMock = new Mock<ITranslationService>();
        translationServiceMock
            .Setup(service => service.TranslateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync("Czesc");

        var qualityServiceMock = new Mock<ISubtitleQualityValidatorService>();
        qualityServiceMock
            .Setup(service => service.ValidateAsync(
                It.IsAny<SubtitleQualityValidationRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SubtitleQualityValidationResult
            {
                IsValid = true,
                Summary = "ok",
                SourceEntryCount = 50,
                TargetEntryCount = 50,
                MinimumTargetEntryCount = 45
            });

        var job = BuildExecutableJob(
            new SubtitleService(NullLogger<SubtitleService>.Instance),
            Mock.Of<ISubtitleExtractionService>(),
            translationServiceMock.Object,
            qualityServiceMock.Object);

        await job.ExecuteAsync(request.Id, CancellationToken.None);

        var expectedPath = Path.Combine(_tempDirectory, mediaBaseName + ".pl.lingarr.srt");
        var choppedPath = Path.Combine(_tempDirectory, "Movie 11 [Bluray-1080p][DTS-HD MA 5.pl.lingarr.srt");
        var updatedRequest = await _dbContext.TranslationRequests.SingleAsync(item => item.Id == request.Id);
        Assert.Equal(expectedPath, updatedRequest.TranslatedSubtitle);
        Assert.True(File.Exists(expectedPath));
        Assert.False(File.Exists(choppedPath));
    }

    [Fact]
    public async Task ExecuteAsync_WhenOnlyOutputCandidateIsSourcePath_FailsInsteadOfPublishingSourceAsTranslation()
    {
        var sourceSubtitlePath = Path.Combine(_tempDirectory, "source.jpn.ass");
        await File.WriteAllTextAsync(sourceSubtitlePath, BuildAssContent(50));

        var movie = CreateMovie(12);
        movie.Path = _tempDirectory;
        _dbContext.Movies.Add(movie);

        var request = new TranslationRequest
        {
            MediaId = movie.Id,
            Title = movie.Title,
            SourceLanguage = "ja",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = TranslationStatus.Pending,
            SubtitleToTranslate = sourceSubtitlePath,
            SourceSubtitleFormat = ".ass",
            SubtitleOutputMode = "match-source",
            RequiredOutputFormats = ".ass",
            IsActive = true
        };

        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var subtitleServiceMock = new Mock<ISubtitleService>();
        subtitleServiceMock
            .Setup(service => service.ReadSubtitles(sourceSubtitlePath))
            .ReturnsAsync(BuildSubtitleItems(50));
        subtitleServiceMock
            .Setup(service => service.WriteSubtitles(
                It.IsAny<string>(),
                It.IsAny<List<SubtitleItem>>(),
                It.IsAny<bool>()))
            .Returns((string path, List<SubtitleItem> subtitles, bool _) =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                return File.WriteAllTextAsync(
                    path,
                    string.Join(Environment.NewLine, subtitles.SelectMany(item => item.TranslatedLines)));
            });
        subtitleServiceMock
            .Setup(service => service.CreateFallbackPaths(
                sourceSubtitlePath,
                "pl",
                "lingarr",
                "-ai-",
                ".ass",
                null))
            .Returns([sourceSubtitlePath]);

        var translationServiceMock = new Mock<ITranslationService>();
        translationServiceMock
            .Setup(service => service.TranslateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync("Czesc");

        var qualityServiceMock = new Mock<ISubtitleQualityValidatorService>();
        qualityServiceMock
            .Setup(service => service.ValidateAsync(
                It.IsAny<SubtitleQualityValidationRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SubtitleQualityValidationResult
            {
                IsValid = true,
                Summary = "ok",
                SourceEntryCount = 50,
                TargetEntryCount = 50,
                MinimumTargetEntryCount = 45
            });

        var job = BuildExecutableJob(
            subtitleServiceMock.Object,
            Mock.Of<ISubtitleExtractionService>(),
            translationServiceMock.Object,
            qualityServiceMock.Object);

        await Assert.ThrowsAsync<Exception>(() => job.ExecuteAsync(request.Id, CancellationToken.None));

        var updatedRequest = await _dbContext.TranslationRequests.SingleAsync(item => item.Id == request.Id);
        Assert.Equal(TranslationStatus.Failed, updatedRequest.Status);
        Assert.NotEqual(sourceSubtitlePath, updatedRequest.TranslatedSubtitle);
    }

    [Fact]
    public async Task ExecuteAsync_WhenEmbeddingInMkv_RefreshesEmbeddedSubtitleIndexBeforeStateRefresh()
    {
        var mediaPath = Path.Combine(_tempDirectory, "movie-20.mkv");
        await File.WriteAllTextAsync(mediaPath, "fake mkv");

        var movie = CreateMovie(20);
        movie.Path = _tempDirectory;
        movie.FileName = Path.GetFileName(mediaPath);

        var sourceSubtitlePath = _embeddedSubtitleCacheService.GetCachePath(
            movie.Id,
            MediaType.Movie,
            streamIndex: 0,
            codecName: "subrip",
            language: "eng");
        await File.WriteAllTextAsync(sourceSubtitlePath, BuildSrtContent(50));

        var request = new TranslationRequest
        {
            MediaId = movie.Id,
            Title = movie.Title,
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            WorkloadKind = TranslationWorkloadKind.Library,
            WorkloadItemKey = "library:Movie:20",
            Status = TranslationStatus.Pending,
            SubtitleToTranslate = sourceSubtitlePath,
            SourceSubtitleFormat = ".srt",
            SubtitleOutputMode = "match-source",
            RequiredOutputFormats = ".srt",
            IsActive = true
        };

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var subtitleService = new SubtitleService(NullLogger<SubtitleService>.Instance);
        var extractionServiceMock = new Mock<ISubtitleExtractionService>();
        extractionServiceMock
            .Setup(service => service.SyncEmbeddedSubtitles(It.IsAny<Movie>()))
            .Returns(Task.CompletedTask);

        var translationServiceMock = new Mock<ITranslationService>();
        translationServiceMock
            .Setup(service => service.TranslateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync("Czesc");

        var mkvEmbeddingServiceMock = new Mock<IMkvEmbeddingService>();
        mkvEmbeddingServiceMock
            .Setup(service => service.WouldExceedPathLimit(It.IsAny<string>()))
            .Returns(false);
        mkvEmbeddingServiceMock
            .Setup(service => service.EmbedSubtitleAsync(
                mediaPath,
                It.IsAny<string>(),
                "pl",
                "pl (Lingarr)",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MkvEmbedResult(true, mediaPath));

        var qualityServiceMock = CreatePassingQualityValidator();
        var job = BuildExecutableJob(
            subtitleService,
            extractionServiceMock.Object,
            translationServiceMock.Object,
            qualityServiceMock.Object,
            new Dictionary<string, string>
            {
                [SettingKeys.Translation.EmbedInContainer] = "true"
            },
            mkvEmbeddingServiceMock.Object);

        await job.ExecuteAsync(request.Id, CancellationToken.None);

        extractionServiceMock.Verify(
            service => service.SyncEmbeddedSubtitles(It.Is<Movie>(item => item.Id == movie.Id)),
            Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_WhenMkvPublicationLosesFinalCas_LeavesReplacementMediaAndSidecarUntouched()
    {
        var mediaPath = Path.Combine(_tempDirectory, "movie-21-cas-race.mkv");
        await File.WriteAllTextAsync(mediaPath, "original media");

        var movie = CreateMovie(21);
        movie.Path = _tempDirectory;
        movie.FileName = Path.GetFileName(mediaPath);

        var sourceSubtitlePath = _embeddedSubtitleCacheService.GetCachePath(
            movie.Id,
            MediaType.Movie,
            streamIndex: 0,
            codecName: "subrip",
            language: "eng");
        await File.WriteAllTextAsync(sourceSubtitlePath, BuildSrtContent(50));

        var request = new TranslationRequest
        {
            MediaId = movie.Id,
            Title = movie.Title,
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            WorkloadKind = TranslationWorkloadKind.Library,
            WorkloadItemKey = "library:Movie:21",
            Status = TranslationStatus.Pending,
            SubtitleToTranslate = sourceSubtitlePath,
            SourceSubtitleFormat = ".srt",
            SubtitleOutputMode = "match-source",
            RequiredOutputFormats = ".srt",
            IsActive = true
        };

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var subtitleService = new SubtitleService(NullLogger<SubtitleService>.Instance);
        var winnerSidecarPath = subtitleService
            .CreateFallbackPaths(mediaPath, "pl", "lingarr", "-ai-", ".srt", null)
            .First();
        var extractionServiceMock = new Mock<ISubtitleExtractionService>();
        extractionServiceMock
            .Setup(service => service.SyncEmbeddedSubtitles(It.IsAny<Movie>()))
            .Returns(Task.CompletedTask);

        var translationServiceMock = new Mock<ITranslationService>();
        translationServiceMock
            .Setup(service => service.TranslateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync("Czesc");

        var mkvEmbeddingServiceMock = new Mock<IMkvEmbeddingService>();
        mkvEmbeddingServiceMock
            .Setup(service => service.WouldExceedPathLimit(It.IsAny<string>()))
            .Returns(false);
        mkvEmbeddingServiceMock
            .Setup(service => service.EmbedSubtitleAsync(
                mediaPath,
                It.IsAny<string>(),
                "pl",
                "pl (Lingarr)",
                It.IsAny<CancellationToken>()))
            .Returns<string, string, string, string?, CancellationToken>(async (path, _, _, _, _) =>
            {
                await File.WriteAllTextAsync(path, "stale worker media");
                return new MkvEmbedResult(true, path);
            });

        var job = BuildExecutableJob(
            subtitleService,
            extractionServiceMock.Object,
            translationServiceMock.Object,
            CreatePassingQualityValidator().Object,
            new Dictionary<string, string>
            {
                [SettingKeys.Translation.EmbedInContainer] = "true"
            },
            mkvEmbeddingServiceMock.Object);
        job.BeforeFinalCompletionCommitAsync = async () =>
        {
            await File.WriteAllTextAsync(mediaPath, "replacement winner media");
            await File.WriteAllTextAsync(winnerSidecarPath, "replacement winner sidecar");
            var winnerPaths = JsonSerializer.Serialize(new[] { winnerSidecarPath });
            await _dbContext.TranslationRequests
                .Where(item => item.Id == request.Id)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.Status, TranslationStatus.Completed)
                    .SetProperty(item => item.IsActive, (bool?)null)
                    .SetProperty(item => item.JobId, (string?)null)
                    .SetProperty(item => item.TranslatedSubtitle, winnerSidecarPath)
                    .SetProperty(item => item.GeneratedSubtitlePaths, winnerPaths));
        };

        await job.ExecuteAsync(request.Id, CancellationToken.None);

        Assert.Equal("replacement winner media", await File.ReadAllTextAsync(mediaPath));
        Assert.Equal("replacement winner sidecar", await File.ReadAllTextAsync(winnerSidecarPath));
        var persistedRequest = await _dbContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);
        Assert.Equal(TranslationStatus.Completed, persistedRequest.Status);
        Assert.Equal(winnerSidecarPath, persistedRequest.TranslatedSubtitle);
    }

    [Fact]
    public async Task ExecuteAsync_WhenReplacementWinsWithIdenticalContent_DoesNotRollBackReplacementFiles()
    {
        var mediaPath = Path.Combine(_tempDirectory, "movie-22-identical-cas-race.mkv");
        await File.WriteAllTextAsync(mediaPath, "original media");

        var movie = CreateMovie(22);
        movie.Path = _tempDirectory;
        movie.FileName = Path.GetFileName(mediaPath);

        var sourceSubtitlePath = _embeddedSubtitleCacheService.GetCachePath(
            movie.Id,
            MediaType.Movie,
            streamIndex: 0,
            codecName: "subrip",
            language: "eng");
        await File.WriteAllTextAsync(sourceSubtitlePath, BuildSrtContent(50));

        var request = new TranslationRequest
        {
            MediaId = movie.Id,
            Title = movie.Title,
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            WorkloadKind = TranslationWorkloadKind.Library,
            WorkloadItemKey = "library:Movie:22",
            Status = TranslationStatus.Pending,
            SubtitleToTranslate = sourceSubtitlePath,
            SourceSubtitleFormat = ".srt",
            SubtitleOutputMode = "match-source",
            RequiredOutputFormats = ".srt",
            IsActive = true
        };

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var subtitleService = new SubtitleService(NullLogger<SubtitleService>.Instance);
        var winnerSidecarPath = subtitleService
            .CreateFallbackPaths(mediaPath, "pl", "lingarr", "-ai-", ".srt", null)
            .First();
        var extractionServiceMock = new Mock<ISubtitleExtractionService>();
        extractionServiceMock
            .Setup(service => service.SyncEmbeddedSubtitles(It.IsAny<Movie>()))
            .Returns(Task.CompletedTask);

        var translationServiceMock = new Mock<ITranslationService>();
        translationServiceMock
            .Setup(service => service.TranslateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync("Czesc");

        var mkvEmbeddingServiceMock = new Mock<IMkvEmbeddingService>();
        mkvEmbeddingServiceMock
            .Setup(service => service.WouldExceedPathLimit(It.IsAny<string>()))
            .Returns(false);
        mkvEmbeddingServiceMock
            .Setup(service => service.EmbedSubtitleAsync(
                mediaPath,
                It.IsAny<string>(),
                "pl",
                "pl (Lingarr)",
                It.IsAny<CancellationToken>()))
            .Returns<string, string, string, string?, CancellationToken>(async (path, _, _, _, _) =>
            {
                await File.WriteAllTextAsync(path, "identical stale media");
                return new MkvEmbedResult(true, path);
            });

        var job = BuildExecutableJob(
            subtitleService,
            extractionServiceMock.Object,
            translationServiceMock.Object,
            CreatePassingQualityValidator().Object,
            new Dictionary<string, string>
            {
                [SettingKeys.Translation.EmbedInContainer] = "true"
            },
            mkvEmbeddingServiceMock.Object);
        job.BeforeFinalCompletionCommitAsync = async () =>
        {
            // A replacement worker completes the request with byte-identical media
            // output. The stale worker must not roll these files back: the identical
            // hash would otherwise pass its ownership check and delete the committed
            // container.
            await File.WriteAllTextAsync(mediaPath, "identical stale media");
            await File.WriteAllTextAsync(winnerSidecarPath, "replacement winner sidecar");
            var winnerPaths = JsonSerializer.Serialize(new[] { winnerSidecarPath });
            await _dbContext.TranslationRequests
                .Where(item => item.Id == request.Id)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.Status, TranslationStatus.Completed)
                    .SetProperty(item => item.IsActive, (bool?)null)
                    .SetProperty(item => item.JobId, (string?)null)
                    .SetProperty(item => item.TranslatedSubtitle, winnerSidecarPath)
                    .SetProperty(item => item.GeneratedSubtitlePaths, winnerPaths));
        };

        await job.ExecuteAsync(request.Id, CancellationToken.None);

        Assert.Equal("identical stale media", await File.ReadAllTextAsync(mediaPath));
        Assert.Equal("replacement winner sidecar", await File.ReadAllTextAsync(winnerSidecarPath));
        var persistedRequest = await _dbContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);
        Assert.Equal(TranslationStatus.Completed, persistedRequest.Status);
        Assert.Equal(winnerSidecarPath, persistedRequest.TranslatedSubtitle);
    }

    [Fact]
    public async Task ExecuteAsync_WhenBatchMkvEmbeddingFails_DoesNotPerformSequentialEmbedsAndMarksRequestFailed()
    {
        var mediaPath = Path.Combine(_tempDirectory, "movie-20-dual.mkv");
        await File.WriteAllTextAsync(mediaPath, "original mkv");

        var movie = CreateMovie(201);
        movie.Path = _tempDirectory;
        movie.FileName = Path.GetFileName(mediaPath);

        var sourceSubtitlePath = _embeddedSubtitleCacheService.GetCachePath(
            movie.Id,
            MediaType.Movie,
            streamIndex: 0,
            codecName: "ass",
            language: "eng");
        await File.WriteAllTextAsync(sourceSubtitlePath, BuildAssContent(50));

        var request = new TranslationRequest
        {
            MediaId = movie.Id,
            Title = movie.Title,
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            WorkloadKind = TranslationWorkloadKind.Library,
            WorkloadItemKey = "library:Movie:201",
            Status = TranslationStatus.Pending,
            SubtitleToTranslate = sourceSubtitlePath,
            SourceSubtitleFormat = ".ass",
            SubtitleOutputMode = "both",
            RequiredOutputFormats = ".ass,.srt",
            IsActive = true
        };

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var translationServiceMock = new Mock<ITranslationService>();
        translationServiceMock
            .Setup(service => service.TranslateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync("Czesc");

        var mkvEmbeddingServiceMock = new Mock<IMkvEmbeddingService>();
        mkvEmbeddingServiceMock
            .Setup(service => service.WouldExceedPathLimit(It.IsAny<string>()))
            .Returns(false);
        mkvEmbeddingServiceMock
            .Setup(service => service.EmbedSubtitlesAsync(
                mediaPath,
                It.IsAny<IReadOnlyCollection<MkvSubtitleInput>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MkvEmbedResult(
                Success: false,
                Error: "forced failure while adding the second subtitle track"));

        var job = BuildExecutableJob(
            new SubtitleService(NullLogger<SubtitleService>.Instance),
            Mock.Of<ISubtitleExtractionService>(),
            translationServiceMock.Object,
            CreatePassingQualityValidator().Object,
            new Dictionary<string, string>
            {
                [SettingKeys.Translation.EmbedInContainer] = "true",
                [SettingKeys.Translation.SubtitleOutputMode] = "both"
            },
            mkvEmbeddingServiceMock.Object);

        var exception = await Assert.ThrowsAsync<TranslationException>(
            () => job.ExecuteAsync(request.Id, CancellationToken.None));

        Assert.Contains("Batch MKV embedding failed", exception.Message);
        Assert.Contains("No multi-output container publication was accepted", exception.Message);
        Assert.Equal("original mkv", await File.ReadAllTextAsync(mediaPath));

        var updatedRequest = await _dbContext.TranslationRequests
            .AsNoTracking()
            .SingleAsync(item => item.Id == request.Id);
        Assert.Equal(TranslationStatus.Failed, updatedRequest.Status);

        mkvEmbeddingServiceMock.Verify(
            service => service.EmbedSubtitlesAsync(
                mediaPath,
                It.Is<IReadOnlyCollection<MkvSubtitleInput>>(items =>
                    items.Count == 2 &&
                    items.Any(item => item.SubtitlePath.EndsWith(".ass", StringComparison.OrdinalIgnoreCase)) &&
                    items.Any(item => item.SubtitlePath.EndsWith(".srt", StringComparison.OrdinalIgnoreCase))),
                It.IsAny<CancellationToken>()),
            Times.Once);
        mkvEmbeddingServiceMock.Verify(
            service => service.EmbedSubtitleAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()),
            Times.Never);

        var failureLog = await _dbContext.TranslationRequestLogs
            .AsNoTracking()
            .Where(log => log.TranslationRequestId == request.Id && log.Level == "Error")
            .Select(log => log.Message + " " + log.Details)
            .SingleAsync();
        Assert.Contains("Batch MKV embedding failed", failureLog);
    }

    [Fact]
    public async Task ExecuteAsync_WhenWritingSidecar_DoesNotRefreshEmbeddedSubtitleIndex()
    {
        var sourceSubtitlePath = Path.Combine(_tempDirectory, "movie-21.en.srt");
        await File.WriteAllTextAsync(sourceSubtitlePath, BuildSrtContent(50));

        var movie = CreateMovie(21);
        movie.Path = _tempDirectory;
        var request = new TranslationRequest
        {
            MediaId = movie.Id,
            Title = movie.Title,
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            WorkloadKind = TranslationWorkloadKind.Library,
            WorkloadItemKey = "library:Movie:21",
            Status = TranslationStatus.Pending,
            SubtitleToTranslate = sourceSubtitlePath,
            SourceSubtitleFormat = ".srt",
            SubtitleOutputMode = "match-source",
            RequiredOutputFormats = ".srt",
            IsActive = true
        };

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var subtitleService = new SubtitleService(NullLogger<SubtitleService>.Instance);
        var extractionServiceMock = new Mock<ISubtitleExtractionService>();
        var translationServiceMock = new Mock<ITranslationService>();
        translationServiceMock
            .Setup(service => service.TranslateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync("Czesc");

        var qualityServiceMock = CreatePassingQualityValidator();
        var job = BuildExecutableJob(
            subtitleService,
            extractionServiceMock.Object,
            translationServiceMock.Object,
            qualityServiceMock.Object);

        await job.ExecuteAsync(request.Id, CancellationToken.None);

        extractionServiceMock.Verify(
            service => service.SyncEmbeddedSubtitles(It.IsAny<Movie>()),
            Times.Never);
        extractionServiceMock.Verify(
            service => service.SyncEmbeddedSubtitles(It.IsAny<Episode>()),
            Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_WhenMissingTranslationIsFullyAutoCompleted_DoesNotMarkRequestFailed()
    {
        var sourceSubtitlePath = Path.Combine(_tempDirectory, "movie-22.en.srt");
        await File.WriteAllTextAsync(sourceSubtitlePath, BuildSrtContent(50));

        var movie = CreateMovie(22);
        movie.Path = _tempDirectory;
        var request = CreatePendingMovieRequest(movie, sourceSubtitlePath);

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var missingException = MissingException((1, "Hello 1", true));
        var translationService = CreateThrowingBatchTranslationService(missingException);
        var siblingApprovalMock = new Mock<ITranslationSiblingSequenceApprovalService>();
        siblingApprovalMock
            .Setup(service => service.ProcessMissingTranslationAsync(
                It.IsAny<TranslationRequest>(),
                missingException,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SiblingSequenceApprovalResult
            {
                CurrentRequestCompleted = true,
                ApprovedPositions = new HashSet<int> { 1 },
                CompletedRequestIds = [request.Id]
            });

        var job = BuildExecutableJob(
            new SubtitleService(NullLogger<SubtitleService>.Instance),
            Mock.Of<ISubtitleExtractionService>(),
            translationService,
            settingOverrides: new Dictionary<string, string>
            {
                [SettingKeys.Translation.UseBatchTranslation] = "true",
                [SettingKeys.Translation.BatchRetryMode] = "none",
                [SettingKeys.Translation.MaxBatchSize] = "3"
            },
            siblingSequenceApprovalService: siblingApprovalMock.Object);

        await job.ExecuteAsync(request.Id, CancellationToken.None);

        Assert.DoesNotContain(
            _dbContext.TranslationRequestLogs,
            log => log.TranslationRequestId == request.Id && log.Level == "Error");
        siblingApprovalMock.Verify(service => service.ProcessMissingTranslationAsync(
            It.Is<TranslationRequest>(item => item.Id == request.Id),
            missingException,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_WhenMissingTranslationIsPartiallyApproved_FailsWithRemainingCues()
    {
        var sourceSubtitlePath = Path.Combine(_tempDirectory, "movie-23.en.srt");
        await File.WriteAllTextAsync(sourceSubtitlePath, BuildSrtContent(50));

        var movie = CreateMovie(23);
        movie.Path = _tempDirectory;
        var request = CreatePendingMovieRequest(movie, sourceSubtitlePath);

        _dbContext.Movies.Add(movie);
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();

        var originalException = MissingException(
            (1, "Hello 1", true),
            (2, "Hello 2", true),
            (3, "Hello 3", true));
        var remainingException = MissingException((3, "Hello 3", true));
        var translationService = CreateThrowingBatchTranslationService(originalException);
        var siblingApprovalMock = new Mock<ITranslationSiblingSequenceApprovalService>();
        siblingApprovalMock
            .Setup(service => service.ProcessMissingTranslationAsync(
                It.IsAny<TranslationRequest>(),
                originalException,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SiblingSequenceApprovalResult
            {
                CurrentRequestCompleted = false,
                ApprovedPositions = new HashSet<int> { 1, 2 },
                RemainingException = remainingException
            });

        var job = BuildExecutableJob(
            new SubtitleService(NullLogger<SubtitleService>.Instance),
            Mock.Of<ISubtitleExtractionService>(),
            translationService,
            settingOverrides: new Dictionary<string, string>
            {
                [SettingKeys.Translation.UseBatchTranslation] = "true",
                [SettingKeys.Translation.BatchRetryMode] = "none",
                [SettingKeys.Translation.MaxBatchSize] = "3"
            },
            siblingSequenceApprovalService: siblingApprovalMock.Object);

        var thrown = await Assert.ThrowsAsync<MissingTranslationException>(
            () => job.ExecuteAsync(request.Id, CancellationToken.None));

        Assert.Equal([3], thrown.MissingCues.Select(cue => cue.Position));
        var errorLog = await _dbContext.TranslationRequestLogs
            .Where(log => log.TranslationRequestId == request.Id && log.Level == "Error")
            .OrderByDescending(log => log.Id)
            .FirstAsync();
        Assert.Contains("positions: 3", errorLog.Details);
        Assert.DoesNotContain("positions: 1, 2, 3", errorLog.Details);
    }

    private static List<SubtitleItem> BuildSubtitleItems(int count)
    {
        return Enumerable.Range(1, count)
            .Select(index => new SubtitleItem
            {
                Position = index,
                StartTime = index * 1_000,
                EndTime = index * 1_000 + 500,
                Lines = [$"Hello {index}"],
                PlaintextLines = [$"Hello {index}"],
                TranslatedLines = []
            })
            .ToList();
    }

    private static TranslationRequest CreatePendingMovieRequest(Movie movie, string sourceSubtitlePath)
    {
        return new TranslationRequest
        {
            MediaId = movie.Id,
            Title = movie.Title,
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            WorkloadKind = TranslationWorkloadKind.Library,
            WorkloadItemKey = $"library:Movie:{movie.Id}",
            Status = TranslationStatus.Pending,
            SubtitleToTranslate = sourceSubtitlePath,
            SourceSubtitleFormat = ".srt",
            SubtitleOutputMode = "match-source",
            RequiredOutputFormats = ".srt",
            IsActive = true
        };
    }

    private static MissingTranslationException MissingException(
        params (int Position, string SourceText, bool Eligible)[] cues)
    {
        return new MissingTranslationException(cues
            .Select(cue => new MissingTranslationCue(cue.Position, cue.SourceText, cue.Eligible))
            .ToList());
    }

    private static Mock<ITranslationService> CreateThrowingTranslationService(Exception exception)
    {
        var translationServiceMock = new Mock<ITranslationService>();
        translationServiceMock
            .Setup(service => service.TranslateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<List<string>?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(exception);
        return translationServiceMock;
    }

    private static ITranslationService CreateThrowingBatchTranslationService(Exception exception)
    {
        return new ThrowingBatchTranslationService(exception);
    }

    private TranslationJob BuildStateTransitionJob(
        ITranslationRequestService translationRequestService,
        IProgressService progressService,
        ITranslationCheckpointService? translationCheckpointService = null,
        ISubtitleExtractionService? extractionService = null)
    {
        return new TranslationJob(
            NullLogger<TranslationJob>.Instance,
            _settingServiceMock.Object,
            _dbContext,
            progressService,
            new SubtitleService(NullLogger<SubtitleService>.Instance),
            Mock.Of<IScheduleService>(),
            Mock.Of<IStatisticsService>(),
            Mock.Of<ITranslationServiceFactory>(),
            translationRequestService,
            Mock.Of<IBatchFallbackService>(),
            extractionService ?? Mock.Of<ISubtitleExtractionService>(),
            Mock.Of<ITranslationCancellationService>(),
            Mock.Of<IMediaStateService>(),
            Mock.Of<ICustomMediaStateService>(),
            Mock.Of<IDeferredRepairService>(),
            Mock.Of<IDashboardService>(),
            Mock.Of<ISourceSubtitleSnapshotService>(),
            Mock.Of<ISourceSubtitleResolver>(),
            _embeddedSubtitleCacheService,
            Mock.Of<IUploadWorkspaceService>(),
            translationCheckpointService);
    }

    [Fact]
    public async Task TryExtractCustomSourceSubtitle_ReportsTheEmbeddedTrackItUsed()
    {
        var source = new CustomSource
        {
            Name = "Folder",
            SourceType = CustomSourceType.MovieRoot,
            RootPath = _tempDirectory
        };
        var item = new CustomMediaItem
        {
            CustomSourceId = 0,
            CustomSource = source,
            ItemKind = CustomMediaItemKind.Movie,
            Title = "Clip",
            FileName = "clip.mkv",
            Path = Path.Combine(_tempDirectory, "clip.mkv"),
            RelativePath = "clip.mkv"
        };
        _dbContext.CustomMediaItems.Add(item);
        await _dbContext.SaveChangesAsync();

        var track = new EmbeddedSubtitle
        {
            StreamIndex = 2,
            Language = "eng",
            CodecName = "subrip",
            IsTextBased = true
        };
        var extractedPath = Path.Combine(_tempDirectory, "clip.eng.srt");
        var extraction = new Mock<ISubtitleExtractionService>();
        extraction.Setup(service => service.ProbeEmbeddedSubtitles(item.Path))
            .ReturnsAsync([track]);
        extraction.Setup(service => service.ExtractSubtitle(item.Path, 2, _tempDirectory, "subrip", "eng"))
            .ReturnsAsync(extractedPath);
        var job = BuildStateTransitionJob(
            Mock.Of<ITranslationRequestService>(),
            Mock.Of<IProgressService>(),
            extractionService: extraction.Object);

        var result = await job.TryExtractCustomSourceSubtitleAsync(
            new TranslationRequest
            {
                Title = item.Title,
                SourceLanguage = "en",
                TargetLanguage = "pl",
                MediaType = MediaType.Movie,
                Status = TranslationStatus.InProgress,
                CustomMediaItemId = item.Id,
                SourceSnapshotStreamIndex = 2
            },
            CancellationToken.None);

        Assert.Equal(extractedPath, result.Path);
        Assert.Same(track, result.Track);
        Assert.True(TranslationJob.ShouldUseEmbeddedSourceSubtitle(result.Path, result.Track));
    }

    private TranslationJob BuildUnsafeKillJob(Mock<IMediaSubtitleProcessor> mediaSubtitleProcessorMock)
    {
        var translationRequestServiceMock = new Mock<ITranslationRequestService>();
        translationRequestServiceMock
            .Setup(service => service.ClearMediaHash(It.IsAny<TranslationRequest>()))
            .Returns(Task.CompletedTask);
        translationRequestServiceMock
            .Setup(service => service.UpdateActiveCount())
            .ReturnsAsync(0);

        var progressServiceMock = new Mock<IProgressService>();
        progressServiceMock
            .Setup(service => service.Emit(It.IsAny<TranslationRequest>(), It.IsAny<int>()))
            .Returns(Task.CompletedTask);

        var mediaStateServiceMock = new Mock<IMediaStateService>();
        mediaStateServiceMock
            .Setup(service => service.UpdateStateAsync(
                It.IsAny<Lingarr.Core.Interfaces.IMedia>(),
                It.IsAny<MediaType>(),
                It.IsAny<bool>()))
            .ReturnsAsync(TranslationState.Failed);

        return new TranslationJob(
            NullLogger<TranslationJob>.Instance,
            _settingServiceMock.Object,
            _dbContext,
            progressServiceMock.Object,
            new SubtitleService(NullLogger<SubtitleService>.Instance),
            Mock.Of<IScheduleService>(),
            Mock.Of<IStatisticsService>(),
            Mock.Of<ITranslationServiceFactory>(),
            translationRequestServiceMock.Object,
            Mock.Of<IBatchFallbackService>(),
            Mock.Of<ISubtitleExtractionService>(),
            Mock.Of<ITranslationCancellationService>(),
            mediaStateServiceMock.Object,
            Mock.Of<ICustomMediaStateService>(),
            Mock.Of<IDeferredRepairService>(),
            Mock.Of<IDashboardService>(),
            Mock.Of<ISourceSubtitleSnapshotService>(),
            Mock.Of<ISourceSubtitleResolver>(),
            _embeddedSubtitleCacheService,
            Mock.Of<IUploadWorkspaceService>(),
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            mediaSubtitleProcessorMock.Object);
    }

    private static Mock<IMediaSubtitleProcessor> CreateMediaSubtitleProcessorMock(int queuedCount)
    {
        var processorMock = new Mock<IMediaSubtitleProcessor>();
        processorMock
            .Setup(processor => processor.ProcessMediaForceAsync(
                It.IsAny<Lingarr.Core.Interfaces.IMedia>(),
                It.IsAny<MediaType>(),
                It.IsAny<bool>(),
                It.IsAny<bool>(),
                It.IsAny<bool>(),
                It.IsAny<bool>(),
                It.IsAny<int?>(),
                It.IsAny<bool>()))
            .ReturnsAsync(queuedCount);
        return processorMock;
    }

    private static TranslationRequest CreateUnsafeSparseMovieRequest(
        Movie movie,
        int requestId,
        string ownerToken)
    {
        return new TranslationRequest
        {
            Id = requestId,
            MediaId = movie.Id,
            Title = movie.Title,
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            WorkloadKind = TranslationWorkloadKind.Library,
            WorkloadItemKey = $"library:Movie:{movie.Id}",
            Status = TranslationStatus.InProgress,
            IsActive = true,
            JobId = ownerToken,
            SubtitleToTranslate = Path.Combine(Path.GetTempPath(), "unsafe-sparse.en.srt"),
            SourceSubtitleFormat = ".srt",
            SubtitleOutputMode = "match-source",
            RequiredOutputFormats = ".srt",
            SourceSubtitleType = SubtitleLanguageHelper.TypeFull,
            SourceSubtitleEntryCount = 1
        };
    }

    private TranslationJob BuildExecutableJob(
        ISubtitleService subtitleService,
        ISubtitleExtractionService extractionService,
        ITranslationService translationService,
        ISubtitleQualityValidatorService? qualityValidatorService = null,
        IReadOnlyDictionary<string, string>? settingOverrides = null,
        IMkvEmbeddingService? mkvEmbeddingService = null,
        ITranslationSiblingSequenceApprovalService? siblingSequenceApprovalService = null,
        ITranslationRequestService? translationRequestServiceOverride = null,
        ISourceSubtitleResolver? sourceSubtitleResolverOverride = null)
    {
        var settingServiceMock = new Mock<ISettingService>();
        settingServiceMock
            .Setup(service => service.GetSettings(It.IsAny<IEnumerable<string>>()))
            .ReturnsAsync((IEnumerable<string> keys) =>
            {
                var settings = keys.ToDictionary(key => key, _ => string.Empty);
                settings[SettingKeys.Translation.ServiceType] = "mock";
                settings[SettingKeys.Translation.FixOverlappingSubtitles] = "false";
                settings[SettingKeys.Translation.StripSubtitleFormatting] = "false";
                settings[SettingKeys.Translation.AddTranslatorInfo] = "false";
                settings[SettingKeys.SubtitleValidation.ValidateSubtitles] = "false";
                settings[SettingKeys.Translation.AiContextPromptEnabled] = "false";
                settings[SettingKeys.Translation.UseBatchTranslation] = "false";
                settings[SettingKeys.Translation.RemoveLanguageTag] = "false";
                settings[SettingKeys.Translation.UseSubtitleTagging] = "true";
                settings[SettingKeys.Translation.SubtitleTag] = "lingarr";
                settings[SettingKeys.Translation.SubtitleTagShort] = "-ai-";
                settings[SettingKeys.Translation.SubtitleOutputMode] = "match-source";
                settings[SettingKeys.Translation.MaxBatchSplitAttempts] = "3";
                settings[SettingKeys.Translation.BatchRetryMode] = "deferred";
                settings[SettingKeys.Translation.RepairContextRadius] = "10";
                settings[SettingKeys.Translation.RepairMaxRetries] = "1";
                settings[SettingKeys.Translation.StripAssDrawingCommands] = "false";
                settings[SettingKeys.Translation.CleanSourceAssDrawings] = "false";
                settings[SettingKeys.Translation.BatchContextEnabled] = "false";
                if (settingOverrides != null)
                {
                    foreach (var (key, value) in settingOverrides)
                    {
                        settings[key] = value;
                    }
                }

                return settings;
            });

        var translationServiceFactoryMock = new Mock<ITranslationServiceFactory>();
        translationServiceFactoryMock
            .Setup(factory => factory.CreateTranslationService("mock"))
            .Returns(translationService);

        var translationRequestServiceMock = new Mock<ITranslationRequestService>();
        translationRequestServiceMock
            .Setup(service => service.UpdateTranslationRequest(
                It.IsAny<TranslationRequest>(),
                It.IsAny<TranslationStatus>(),
                It.IsAny<string?>()))
            .ReturnsAsync((TranslationRequest value, TranslationStatus status, string? _) =>
            {
                value.Status = status;
                value.IsActive = null;
                return value;
            });
        translationRequestServiceMock
            .Setup(service => service.ClearMediaHash(It.IsAny<TranslationRequest>()))
            .Returns(Task.CompletedTask);
        translationRequestServiceMock
            .Setup(service => service.UpdateActiveCount())
            .ReturnsAsync(0);

        var cancellationServiceMock = new Mock<ITranslationCancellationService>();
        cancellationServiceMock
            .Setup(service => service.RegisterJob(It.IsAny<int>()))
            .Returns(CancellationToken.None);

        var progressServiceMock = new Mock<IProgressService>();
        progressServiceMock
            .Setup(service => service.Emit(It.IsAny<TranslationRequest>(), It.IsAny<int>()))
            .Returns(Task.CompletedTask);

        var mediaStateServiceMock = new Mock<IMediaStateService>();
        mediaStateServiceMock
            .Setup(service => service.UpdateStateAsync(It.IsAny<Lingarr.Core.Interfaces.IMedia>(), It.IsAny<MediaType>(), It.IsAny<bool>()))
            .ReturnsAsync(TranslationState.Complete);

        var statisticsServiceMock = new Mock<IStatisticsService>();
        statisticsServiceMock
            .Setup(service => service.UpdateTranslationStatisticsFromSubtitles(
                It.IsAny<TranslationRequest>(),
                It.IsAny<string>(),
                It.IsAny<List<SubtitleItem>>()))
            .ReturnsAsync(0);

        var dashboardServiceMock = new Mock<IDashboardService>();
        dashboardServiceMock
            .Setup(service => service.LogError(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string?>()))
            .Returns(Task.CompletedTask);

        var sourceSnapshotServiceMock = new Mock<ISourceSubtitleSnapshotService>();
        sourceSnapshotServiceMock
            .Setup(service => service.CreateExternalSnapshot(It.IsAny<string>(), It.IsAny<string>()))
            .Returns(new SourceSubtitleSnapshot
            {
                Version = SourceSubtitleSnapshot.CurrentVersion,
                SourceType = SourceSubtitleSnapshot.ExternalType,
                SourceLanguage = "en",
                Identity = "external",
                Fingerprint = "fingerprint-external",
                FileSizeBytes = 1
            });
        sourceSnapshotServiceMock
            .Setup(service => service.CreateEmbeddedSnapshot(It.IsAny<EmbeddedSubtitle>(), It.IsAny<string>()))
            .Returns((EmbeddedSubtitle subtitle, string _) => new SourceSubtitleSnapshot
            {
                Version = SourceSubtitleSnapshot.CurrentVersion,
                SourceType = SourceSubtitleSnapshot.EmbeddedType,
                SourceLanguage = "en",
                Identity = $"embedded:{subtitle.StreamIndex}",
                Fingerprint = "fingerprint-embedded",
                FileSizeBytes = 1,
                StreamIndex = subtitle.StreamIndex
            });

        var sourceSubtitleResolverMock = sourceSubtitleResolverOverride == null
            ? new Mock<ISourceSubtitleResolver>()
            : Mock.Get(sourceSubtitleResolverOverride);
        if (sourceSubtitleResolverOverride == null)
        {
            SetupPreparedTranslationSource(sourceSubtitleResolverMock);
        }
        sourceSubtitleResolverMock
            .Setup(service => service.ResolveReadableSourcePathAsync(
                It.IsAny<TranslationRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((TranslationRequest value, CancellationToken _) => value.SubtitleToTranslate);

        return new TranslationJob(
            NullLogger<TranslationJob>.Instance,
            settingServiceMock.Object,
            _dbContext,
            progressServiceMock.Object,
            subtitleService,
            Mock.Of<IScheduleService>(),
            statisticsServiceMock.Object,
            translationServiceFactoryMock.Object,
            translationRequestServiceOverride ?? translationRequestServiceMock.Object,
            Mock.Of<IBatchFallbackService>(),
            extractionService,
            cancellationServiceMock.Object,
            mediaStateServiceMock.Object,
            Mock.Of<ICustomMediaStateService>(),
            Mock.Of<IDeferredRepairService>(),
            dashboardServiceMock.Object,
            sourceSnapshotServiceMock.Object,
            sourceSubtitleResolverMock.Object,
            _embeddedSubtitleCacheService,
            Mock.Of<IUploadWorkspaceService>(),
            null,
            null,
            qualityValidatorService,
            null,
            null,
            mkvEmbeddingService,
            siblingSequenceApprovalService);
    }

    private void SetupPreparedTranslationSource(Mock<ISourceSubtitleResolver> resolverMock)
    {
        resolverMock
            .Setup(service => service.PrepareTranslationSourceAsync(
                It.IsAny<TranslationRequest>(),
                It.IsAny<TranslationSourcePreparationOptions>(),
                It.IsAny<CancellationToken>()))
            .Returns((TranslationRequest request, TranslationSourcePreparationOptions _, CancellationToken _) =>
                CreatePreparedTranslationSourceAsync(request));
    }

    private async Task<PreparedTranslationSource?> CreatePreparedTranslationSourceAsync(TranslationRequest request)
    {
        var subtitlePath = request.SubtitleToTranslate;
        if (string.IsNullOrWhiteSpace(subtitlePath) || !File.Exists(subtitlePath))
        {
            return null;
        }

        EmbeddedSubtitle? selectedSubtitle = null;
        if (request.MediaId.HasValue)
        {
            var exactPathMatch = _dbContext.EmbeddedSubtitles
                .Where(subtitle => subtitle.ExtractedPath == subtitlePath || subtitle.OcrExtractedPath == subtitlePath);
            selectedSubtitle = request.MediaType == MediaType.Movie
                ? await exactPathMatch.FirstOrDefaultAsync(subtitle => subtitle.MovieId == request.MediaId.Value)
                : await exactPathMatch.FirstOrDefaultAsync(subtitle => subtitle.EpisodeId == request.MediaId.Value);
        }

        return new PreparedTranslationSource(
            subtitlePath,
            selectedSubtitle,
            Math.Max(0, SubtitleExtractionService.CountSubtitleEntries(subtitlePath)),
            false);
    }

    private static Mock<ISubtitleQualityValidatorService> CreatePassingQualityValidator()
    {
        var qualityServiceMock = new Mock<ISubtitleQualityValidatorService>();
        qualityServiceMock
            .Setup(service => service.ValidateAsync(
                It.IsAny<SubtitleQualityValidationRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SubtitleQualityValidationResult
            {
                IsValid = true,
                Summary = "ok",
                SourceEntryCount = 50,
                TargetEntryCount = 50,
                MinimumTargetEntryCount = 45
            });

        return qualityServiceMock;
    }

    private static string BuildSrtContent(int count)
    {
        return string.Join(
            Environment.NewLine + Environment.NewLine,
            Enumerable.Range(1, count).Select(index =>
            {
                var start = TimeSpan.FromSeconds(index);
                var end = TimeSpan.FromSeconds(index + 1);
                return $"{index}{Environment.NewLine}{start:hh\\:mm\\:ss},000 --> {end:hh\\:mm\\:ss},000{Environment.NewLine}Hello {index}";
            }));
    }

    private static string BuildExtractedAssContent(int streamIndex, int entries)
    {
        return $"{SubtitleExtractionService.ExtractionMarkerPrefix} StreamIndex={streamIndex}, Entries={entries}{Environment.NewLine}{Environment.NewLine}" +
               BuildAssContent(entries);
    }

    private static string BuildAssContent(int entries)
    {
        var dialogueLines = string.Join(
            Environment.NewLine,
            Enumerable.Range(1, entries)
                .Select(index => $"Dialogue: 0,0:00:{index % 60:00}.00,0:00:{(index % 60) + 1:00}.00,Default,,0,0,0,,Hello {index}"));

        return $"""
            [Script Info]
            Title: Example

            [V4+ Styles]
            Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
            Style: Default,Arial,28,&H00FFFFFF,&H000000FF,&H00000000,&H00000000,0,0,0,0,100,100,0,0,1,2,2,2,10,10,10,1

            [Events]
            Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
            {dialogueLines}
            """;
    }

    private sealed class ThrowingBatchTranslationService : ITranslationService, IBatchTranslationService
    {
        private readonly Exception _exception;

        public ThrowingBatchTranslationService(Exception exception)
        {
            _exception = exception;
        }

        public Task<string> TranslateAsync(
            string text,
            string sourceLanguage,
            string targetLanguage,
            List<string>? contextLinesBefore,
            List<string>? contextLinesAfter,
            CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("This test service should be used through batch translation.");
        }

        public Task<Dictionary<int, string>> TranslateBatchAsync(
            List<BatchSubtitleItem> subtitleBatch,
            string sourceLanguage,
            string targetLanguage,
            List<string>? preContext,
            List<string>? postContext,
            CancellationToken cancellationToken)
        {
            return Task.FromException<Dictionary<int, string>>(_exception);
        }

        public Task<List<SourceLanguage>> GetLanguages()
            => Task.FromResult(new List<SourceLanguage>());

        public Task<ModelsResponse> GetModels()
            => Task.FromResult(new ModelsResponse());
    }

    public void Dispose()
    {
        _dbContext.Dispose();
        _connection.Close();
        _connection.Dispose();

        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }

    private static Movie CreateMovie(int id) => new()
    {
        Id = id,
        RadarrId = id,
        Title = $"Movie {id}",
        FileName = $"movie-{id}.mkv",
        Path = "/movies",
        DateAdded = DateTime.UtcNow
    };
}
