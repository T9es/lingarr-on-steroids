using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Lingarr.Core.Entities;
using Lingarr.Server.Interfaces.Services.Subtitle;
using Lingarr.Server.Models.FileSystem;
using Lingarr.Server.Services.Subtitle;
using Moq;
using Xunit;

namespace Lingarr.Server.Tests.Services.Subtitle;

public class TargetDialogueFloorTests : IDisposable
{
    private const int FixedFloor = SubtitleExtractionService.MinimumDialogueEntries;

    private readonly string _directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private readonly Mock<IMediaDurationProvider> _durationProvider = new();

    public TargetDialogueFloorTests()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "episode.mkv"), string.Empty);
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData(null, 50)]
    [InlineData(0.0, 50)]
    [InlineData(-30.0, 50)]
    [InlineData(double.NaN, 50)]
    [InlineData(60.0, 10)]
    [InlineData(270.0, 12)]
    [InlineData(600.0, 25)]
    [InlineData(1200.0, 50)]
    public void GetMinimumTargetDialogueEntries_ScalesDownForShortMediaAndFallsBackWhenUnknown(
        double? durationSeconds,
        int expectedFloor)
    {
        Assert.Equal(expectedFloor, SubtitleExtractionService.GetMinimumTargetDialogueEntries(durationSeconds));
    }

    [Theory]
    [InlineData(1500.0)]
    [InlineData(2400.0)]
    [InlineData(7200.0)]
    public void GetMinimumTargetDialogueEntries_NeverRaisesTheFloorForLongMedia(double durationSeconds)
    {
        // The source floor climbs to 100 for long films; a translation judged by it would turn
        // complete translations into "sparse" ones.
        Assert.True(SubtitleExtractionService.GetMinimumDialogueEntries(durationSeconds) > FixedFloor);
        Assert.Equal(FixedFloor, SubtitleExtractionService.GetMinimumTargetDialogueEntries(durationSeconds));
    }

    [Fact]
    public async Task ResolveAsync_WithoutProvider_UsesTheFixedFloor()
    {
        var polish = WriteSubtitle("episode.pl.srt", "pl", entries: 12);

        var floor = await TargetDialogueFloor.ResolveAsync(null, Media(), [polish], ["pl"]);

        Assert.Equal(FixedFloor, floor);
    }

    [Fact]
    public async Task ResolveAsync_WithSparseTargetFile_ScalesTheFloorToTheRuntime()
    {
        var polish = WriteSubtitle("episode.pl.srt", "pl", entries: 12);
        _durationProvider
            .Setup(provider => provider.GetDurationSecondsAsync(
                Path.Combine(_directory, "episode.mkv"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((double?)270);

        var floor = await TargetDialogueFloor.ResolveAsync(_durationProvider.Object, Media(), [polish], ["pl"]);

        Assert.Equal(12, floor);
    }

    [Fact]
    public async Task ResolveAsync_WithUnknownRuntime_UsesTheFixedFloor()
    {
        var polish = WriteSubtitle("episode.pl.srt", "pl", entries: 12);
        _durationProvider
            .Setup(provider => provider.GetDurationSecondsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((double?)null);

        var floor = await TargetDialogueFloor.ResolveAsync(_durationProvider.Object, Media(), [polish], ["pl"]);

        Assert.Equal(FixedFloor, floor);
    }

    [Fact]
    public async Task ResolveAsync_WhenNoTargetFileIsSparse_DoesNotProbeTheMedia()
    {
        var polish = WriteSubtitle("episode.pl.srt", "pl", entries: FixedFloor);

        var floor = await TargetDialogueFloor.ResolveAsync(_durationProvider.Object, Media(), [polish], ["pl"]);

        Assert.Equal(FixedFloor, floor);
        _durationProvider.Verify(
            provider => provider.GetDurationSecondsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ResolveAsync_WhenOnlyANonTargetLanguageFileIsSparse_DoesNotProbeTheMedia()
    {
        var englishSigns = WriteSubtitle("episode.en.srt", "en", entries: 3);

        var floor = await TargetDialogueFloor.ResolveAsync(
            _durationProvider.Object,
            Media(),
            [englishSigns],
            ["pl"]);

        Assert.Equal(FixedFloor, floor);
        _durationProvider.Verify(
            provider => provider.GetDurationSecondsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ResolveAsync_WhenTheMediaFileIsMissing_UsesTheFixedFloor()
    {
        var polish = WriteSubtitle("episode.pl.srt", "pl", entries: 12);
        var missingMedia = new Movie
        {
            Id = 1,
            RadarrId = 1,
            Title = "Missing",
            Path = _directory,
            FileName = "not-there",
            DateAdded = DateTime.UtcNow
        };

        var floor = await TargetDialogueFloor.ResolveAsync(
            _durationProvider.Object,
            missingMedia,
            [polish],
            ["pl"]);

        Assert.Equal(FixedFloor, floor);
        _durationProvider.Verify(
            provider => provider.GetDurationSecondsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    private Movie Media() => new()
    {
        Id = 1,
        RadarrId = 1,
        Title = "Short Episode",
        Path = _directory,
        FileName = "episode",
        DateAdded = DateTime.UtcNow
    };

    private Subtitles WriteSubtitle(string fileName, string language, int entries)
    {
        var path = Path.Combine(_directory, fileName);
        File.WriteAllText(path, BuildSrt(entries));
        return new Subtitles
        {
            FileName = fileName,
            Path = path,
            Language = language,
            Format = ".srt"
        };
    }

    internal static string BuildSrt(int entries)
    {
        var builder = new StringBuilder();
        for (var index = 1; index <= entries; index++)
        {
            var start = TimeSpan.FromSeconds(index * 4);
            var end = start + TimeSpan.FromSeconds(3);
            builder.AppendLine(index.ToString());
            builder.AppendLine($"{start:hh\\:mm\\:ss}," + "000 --> " + $"{end:hh\\:mm\\:ss}," + "000");
            builder.AppendLine($"Spoken line number {index} about the day");
            builder.AppendLine();
        }

        return builder.ToString();
    }
}
