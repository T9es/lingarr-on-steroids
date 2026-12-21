using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lingarr.Core.Configuration;
using Lingarr.Core.Data;
using Lingarr.Core.Entities;
using Lingarr.Core.Enum;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Models;
using Lingarr.Server.Interfaces.Services.Subtitle;
using Lingarr.Server.Models.FileSystem;
using Lingarr.Server.Models.Subtitle;
using Lingarr.Server.Services;
using Lingarr.Server.Services.Subtitle;
using Lingarr.Server.Services.Translation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Lingarr.Server.Tests.Services.Subtitle;

/// <summary>
/// Which source automatic mode picks when the media offers several languages, with the real
/// language scores and real files on disk.
/// </summary>
public sealed class SourceLanguageChoiceTests : IDisposable
{
    private const string MediaName = "Example.Show.S01E01.Where.Is.Home";
    private const int EpisodeId = 7;

    private readonly string _directory = Directory.CreateTempSubdirectory("lingarr-choice-").FullName;
    private readonly LingarrDbContext _dbContext = new(new DbContextOptionsBuilder<LingarrDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options);
    private readonly Mock<ISettingService> _settings = new();
    private readonly Mock<IMediaDurationProvider> _duration = new();
    private readonly SubtitleService _subtitleService = new(NullLogger<SubtitleService>.Instance);
    private readonly SubtitleSourceSelectionService _selection;
    private readonly SourceSubtitleSnapshotService _service;
    private readonly Episode _episode;

    public SourceLanguageChoiceTests()
    {
        _settings.Setup(s => s.GetSetting(SettingKeys.Translation.SourceLanguageMode)).ReturnsAsync("auto");
        _duration
            .Setup(d => d.GetDurationSecondsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(1400);
        File.WriteAllText(Path.Combine(_directory, MediaName + ".mkv"), "video");
        _episode = new Episode
        {
            Id = EpisodeId,
            SonarrId = EpisodeId,
            EpisodeNumber = 1,
            Title = "Where Is Home",
            Path = _directory,
            FileName = MediaName,
            SeasonId = 1,
            Season = null!
        };
        _dbContext.Episodes.Add(_episode);
        _dbContext.SaveChanges();
        _selection = new SubtitleSourceSelectionService(
            _subtitleService,
            NullLogger<SubtitleSourceSelectionService>.Instance,
            new TranslationQualityScorer());
        _service = new SourceSubtitleSnapshotService(
            _dbContext,
            _settings.Object,
            _subtitleService,
            NullLogger<SourceSubtitleSnapshotService>.Instance,
            _selection,
            _duration.Object);
    }

    public void Dispose()
    {
        _dbContext.Dispose();
        Directory.Delete(_directory, recursive: true);
    }

    [Theory]
    [InlineData("dan", "rum")]
    [InlineData("ger", "cze")]
    public async Task EmbeddedTracks_EnglishWinsOverEarlierTracks(string first, string second)
    {
        AddTrack(0, first);
        AddTrack(1, second);
        AddTrack(2, "eng");

        var snapshot = await ResolveAsync();

        Assert.Equal(("en", 2), (snapshot!.SourceLanguage, snapshot.StreamIndex));
    }

    [Fact]
    public async Task EmbeddedTracks_ACaptionTrackInABetterLanguageStaysBehindOrdinaryDialogue()
    {
        AddTrack(0, "fre");
        AddTrack(1, "eng", "English SDH");

        Assert.Equal("fr", (await ResolveAsync())!.SourceLanguage);
    }

    [Fact]
    public async Task EmbeddedTracks_AShortTrackLosesToTheFullOneInItsLanguage()
    {
        AddTrack(0, "eng", "Non English Parts", entries: 90, dialogue: 90);
        AddTrack(1, "eng", "English", entries: 1_200, dialogue: 1_200);

        Assert.Equal(1, (await ResolveAsync())!.StreamIndex);
    }

    [Fact]
    public async Task ExternalFile_InAWeakerLanguage_LosesToACompleteEmbeddedTrack()
    {
        WriteSubtitle(".ar.srt", 400);
        AddTrack(0, "eng");

        Assert.Equal(("en", SourceSubtitleSnapshot.EmbeddedType), Describe(await ResolveAsync()));
    }

    [Fact]
    public async Task ExternalFile_InAnEquallyGoodLanguage_Wins()
    {
        WriteSubtitle(".en.srt", 400);
        AddTrack(0, "eng");

        Assert.Equal(("en", SourceSubtitleSnapshot.ExternalType), Describe(await ResolveAsync()));
    }

    [Fact]
    public async Task ExternalFile_TooShortForTheRuntime_LosesToTheEmbeddedTrackInItsLanguage()
    {
        WriteSubtitle(".en.srt", 55);
        AddTrack(0, "eng", entries: 900, dialogue: 900);

        Assert.Equal(("en", SourceSubtitleSnapshot.EmbeddedType), Describe(await ResolveAsync()));
    }

    [Fact]
    public async Task ExternalFile_ThatEndsLongBeforeTheVideo_LosesToTheEmbeddedTrackInItsLanguage()
    {
        WriteSubtitle(".en.srt", 400, lastSecond: 1_000);
        AddTrack(0, "eng");

        Assert.Equal(("en", SourceSubtitleSnapshot.EmbeddedType), Describe(await ResolveAsync()));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(30, true)]
    public async Task ExternalFile_ThatEndsLongBeforeTheVideo_LosesToAForcedTrackUntilThatIsKnownToBeShort(
        int? forcedEntries, bool usesFile)
    {
        WriteSubtitle(".en.srt", 400, lastSecond: 1_000);
        var forced = AddTrack(0, "eng", "Example_English", forcedEntries, forcedEntries);
        forced.IsForced = true;
        await _dbContext.SaveChangesAsync();

        var external = await _service.ResolveExternalSourceWithAutoAsync(_episode, null, true, ["pl"]);

        Assert.Equal(usesFile, external != null);
    }

    [Fact]
    public async Task ExternalFile_ThatEndsLongBeforeTheVideo_IsUsedWhenThereIsNoTrackInItsLanguage()
    {
        WriteSubtitle(".en.srt", 400, lastSecond: 1_000);
        AddTrack(0, "fre");

        Assert.Equal(("en", SourceSubtitleSnapshot.ExternalType), Describe(await ResolveAsync()));
    }

    [Theory]
    [InlineData("1\n00:01:02,000 --> 01:02:03,900\nText\n\n2\n00:00:01,000 --> 00:00:02,000\nText\n", 3723)]
    [InlineData("WEBVTT\n\n00:01.000 --> 02:03.900 align:start\nText\n", 123)]
    [InlineData("[Events]\nComment: 0,0:00:00.00,9:00:00.00,A,,0,0,0,,x\nDialogue: 0,0:00:01.00,0:20:03.50,A,,0,0,0,,x\n", 1203)]
    [InlineData("no timing at all", null)]
    public void LastEntryEnd_IsReadFromEveryFormat(string content, int? expectedSeconds)
    {
        var path = Path.Combine(_directory, "timing.txt");
        File.WriteAllText(path, content);

        Assert.Equal(expectedSeconds, SubtitleExtractionService.GetLastEntryEndSeconds(path));
    }

    [Fact]
    public async Task ExternalFiles_TheBetterLanguageWins()
    {
        WriteSubtitle(".ar.srt", 900);
        WriteSubtitle(".en.srt", 400);

        Assert.Equal("en", (await ResolveAsync())!.SourceLanguage);
    }

    [Fact]
    public async Task ExternalFile_WithoutALanguageInItsName_IsIdentifiedByItsText()
    {
        // "Is" in the title is also the code for Icelandic.
        WriteSubtitle(".srt", 400);

        Assert.Equal("en", (await ResolveAsync())!.SourceLanguage);
    }

    [Fact]
    public async Task FinishedTranslation_IsNotOutdated_WhenOnlyThePreferenceChanged()
    {
        var danish = AddTrack(0, "dan");
        AddTrack(1, "eng");
        await AddFinishedRequestAsync(_service.CreateEmbeddedSnapshot(danish, "da"), "da");

        var current = await ResolveAsync();

        Assert.Equal("en", current!.SourceLanguage);
        Assert.Empty(await _service.GetStaleTargetLanguagesAsync(EpisodeId, MediaType.Episode, ["pl"], current));
    }

    [Fact]
    public async Task FinishedTranslation_IsNotOutdated_WhenAFileWithoutALanguageIsRecognisedNow()
    {
        // Earlier versions ignored such a file, so it can be newer than the translation.
        var english = AddTrack(0, "eng");
        await AddFinishedRequestAsync(_service.CreateEmbeddedSnapshot(english, "en"), "en");
        File.SetLastWriteTimeUtc(WriteSubtitle(".srt", 400), DateTime.UtcNow.AddHours(1));

        var current = await ResolveAsync();

        Assert.Equal(SourceSubtitleSnapshot.ExternalType, current!.SourceType);
        Assert.Empty(await _service.GetStaleTargetLanguagesAsync(EpisodeId, MediaType.Episode, ["pl"], current));
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task FinishedTranslation_WithoutAFingerprint_IsOutdatedOnlyWhenItsFileChanged(
        bool sourceChanged, int expectedOutdated)
    {
        var arabic = WriteSubtitle(".ar.srt", 400);
        WriteSubtitle(".en.srt", 400);
        var request = NewRequest("ar", arabic);
        request.Status = TranslationStatus.Completed;
        request.CompletedAt = DateTime.UtcNow.AddMinutes(1);
        request.SourceDedupeKey = "primary";
        request.GeneratedSubtitlePaths = """["/media/example.pl.srt"]""";
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();
        if (sourceChanged)
        {
            File.SetLastWriteTimeUtc(arabic, DateTime.UtcNow.AddHours(1));
        }

        var stale = await _service.GetStaleTargetLanguagesAsync(
            EpisodeId, MediaType.Episode, ["pl"], await ResolveAsync());

        Assert.Equal(expectedOutdated, stale.Count);
    }

    [Theory]
    [InlineData(".de.srt", SourceSubtitleSnapshot.ExternalType)] // the user labelled it
    [InlineData(".srt", SourceSubtitleSnapshot.EmbeddedType)]    // only its text says German
    public async Task ExternalFile_WithoutALabel_LosesToEnglishCaptions(string suffix, string expectedType)
    {
        AddTrack(0, "eng", "SDH");
        var path = WriteSubtitle(suffix, 400);
        File.WriteAllText(path, string.Join('\n', Enumerable.Range(1, 400).Select(index =>
            $"{index}\n{TimeSpan.FromSeconds(index * 3):hh\\:mm\\:ss},000 --> " +
            $"{TimeSpan.FromSeconds(index * 3 + 2):hh\\:mm\\:ss},000\nIch weiß nicht, was das ist und wo wir sind {index}.\n")));

        Assert.Equal(expectedType, (await ResolveAsync())?.SourceType);
    }

    [Fact]
    public async Task ExternalFile_WithGarbledText_IsNotUsedWithoutALabel()
    {
        var path = WriteSubtitle(".srt", 400);
        File.WriteAllText(path, File.ReadAllText(path).Replace("think", "th\uFFFDnk"));

        Assert.NotEqual("en", (await ResolveAsync())?.SourceLanguage);
    }

    [Theory]
    [InlineData("match-source", TranslationState.Complete, TranslationState.Complete)] // finished before the update
    [InlineData("match-source", TranslationState.Pending, TranslationState.Pending)]   // never finished
    public async Task State_WhenTheNewChoiceHasAnotherFormat_KeepsFinishedMedia(
        string outputMode, TranslationState before, TranslationState expected)
    {
        AddTrack(0, "dan");
        AddTrack(1, "eng").CodecName = "ass";
        WriteSubtitle(".pl.srt", 400);
        _episode.TranslationState = before;
        _episode.StateSettingsVersion = 1;
        await _dbContext.SaveChangesAsync();
        _settings.Setup(s => s.GetSetting(SettingKeys.Translation.SubtitleOutputMode)).ReturnsAsync(outputMode);
        _settings.Setup(s => s.GetSetting(SettingKeys.Translation.LanguageSettingsVersion)).ReturnsAsync("1");
        _settings.Setup(s => s.GetSettingAsJson<SourceLanguage>(SettingKeys.Translation.TargetLanguages))
            .ReturnsAsync([new SourceLanguage { Code = "pl", Name = "Polish" }]);
        _settings.Setup(s => s.GetSettingAsJson<SourceLanguage>(SettingKeys.Translation.SourceLanguages))
            .ReturnsAsync([]);
        _dbContext.Seasons.Add(new Season
        {
            Id = 1, SeasonNumber = 1, ShowId = 1,
            Show = new Show { Id = 1, SonarrId = 1, Title = "Example", Path = _directory, DateAdded = DateTime.UtcNow }
        });
        await _dbContext.SaveChangesAsync();
        var state = new MediaStateService(
            _dbContext, _settings.Object, _subtitleService, _service, Mock.Of<IEmbeddedSubtitleCacheService>(),
            NullLogger<MediaStateService>.Instance, _selection, _duration.Object);

        Assert.Equal(expected, await state.UpdateStateAsync(_episode, MediaType.Episode));
    }

    [Fact]
    public async Task FinishedTranslation_IsOutdated_WhenABetterFileArrivedLater()
    {
        var danish = AddTrack(0, "dan");
        await AddFinishedRequestAsync(_service.CreateEmbeddedSnapshot(danish, "da"), "da");
        File.SetLastWriteTimeUtc(WriteSubtitle(".en.srt", 400), DateTime.UtcNow.AddHours(1));

        var current = await ResolveAsync();

        Assert.Equal(["pl"], await _service.GetStaleTargetLanguagesAsync(
            EpisodeId, MediaType.Episode, ["pl"], current));
    }

    [Fact]
    public async Task FinishedTranslation_IsOutdated_WhenItsOwnSourceChanged()
    {
        var path = WriteSubtitle(".en.srt", 400);
        await AddFinishedRequestAsync(_service.CreateExternalSnapshot(path, "en"), "en", path);
        WriteSubtitle(".en.srt", 500);

        Assert.Equal(["pl"], await _service.GetStaleTargetLanguagesAsync(
            EpisodeId, MediaType.Episode, ["pl"], await ResolveAsync()));
    }

    [Fact]
    public async Task Retry_SwitchesFromAMissingSourceToTheOneAvailableNow()
    {
        var path = WriteSubtitle(".en.srt", 400);
        var request = NewRequest("fr", Path.Combine(_directory, "gone.fr.srt"));
        request.SourceSnapshotIdentity = "external|fr|gone";

        Assert.True(await _service.TrySwitchToCurrentSourceAsync(request));
        Assert.Equal(("en", path), (request.SourceLanguage, request.SubtitleToTranslate));
    }

    [Fact]
    public async Task Retry_DoesNotSwitchWhenTheSameSourceWouldBePicked()
    {
        var path = WriteSubtitle(".en.srt", 400);
        var request = NewRequest("en", path);
        request.SourceSnapshotIdentity = _service.CreateExternalSnapshot(path, "en").Identity;

        Assert.False(await _service.TrySwitchToCurrentSourceAsync(request));
    }

    [Fact]
    public async Task Retry_DoesNotSwitchWhenThereIsNoUsableSource()
    {
        Assert.False(await _service.TrySwitchToCurrentSourceAsync(NewRequest("en", null)));
    }

    private Task<SourceSubtitleSnapshot?> ResolveAsync() =>
        _service.ResolveCurrentSnapshotWithAutoAsync(
            _episode,
            MediaType.Episode,
            _dbContext.EmbeddedSubtitles.Where(track => track.EpisodeId == EpisodeId).ToList(),
            null,
            useAutoMode: true,
            targetLanguages: ["pl"]);

    private static (string?, string?) Describe(SourceSubtitleSnapshot? snapshot) =>
        (snapshot?.SourceLanguage, snapshot?.SourceType);

    private EmbeddedSubtitle AddTrack(
        int stream, string language, string? title = null, int? entries = null, int? dialogue = null)
    {
        var track = new EmbeddedSubtitle
        {
            EpisodeId = EpisodeId,
            StreamIndex = stream,
            Language = language,
            Title = title,
            CodecName = "subrip",
            IsTextBased = true,
            EntryCount = entries,
            DialogueEntryCount = dialogue
        };
        _dbContext.EmbeddedSubtitles.Add(track);
        _dbContext.SaveChanges();
        return track;
    }

    /// <summary>Writes entries spread evenly up to <paramref name="lastSecond"/> of the 1400 second episode.</summary>
    private string WriteSubtitle(string suffix, int entries, int lastSecond = 1_350)
    {
        var path = Path.Combine(_directory, MediaName + suffix);
        File.WriteAllText(path, string.Join('\n', Enumerable.Range(1, entries).Select(index =>
        {
            var second = TimeSpan.FromSeconds(index * lastSecond / entries);
            return $"{index}\n{second:hh\\:mm\\:ss},000 --> {second:hh\\:mm\\:ss},900\n" +
                   $"I think that you and I will have to do this for number {index}.\n";
        })));
        return path;
    }

    private TranslationRequest NewRequest(string sourceLanguage, string? path) => new()
    {
        MediaId = EpisodeId,
        MediaType = MediaType.Episode,
        Title = "Example",
        SourceLanguage = sourceLanguage,
        TargetLanguage = "pl",
        SubtitleToTranslate = path,
        Status = TranslationStatus.Pending
    };

    private async Task AddFinishedRequestAsync(
        SourceSubtitleSnapshot source, string sourceLanguage, string? path = null)
    {
        var request = NewRequest(sourceLanguage, path);
        request.Status = TranslationStatus.Completed;
        request.CompletedAt = DateTime.UtcNow.AddMinutes(1);
        request.SourceDedupeKey = "primary";
        request.GeneratedSubtitlePaths = """["/media/example.pl.srt"]""";
        request.SourceSnapshotVersion = source.Version;
        request.SourceSnapshotType = source.SourceType;
        request.SourceSnapshotIdentity = source.Identity;
        request.SourceSnapshotFingerprint = source.Fingerprint;
        request.SourceSnapshotStreamIndex = source.StreamIndex;
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();
    }
}
