using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Lingarr.Core.Entities;
using Lingarr.Server.Interfaces.Services.Subtitle;
using Lingarr.Server.Services.Subtitle;
using Moq;
using Xunit;

namespace Lingarr.Server.Tests.Services.Subtitle;

public class SourceSelectionRuntimeTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private readonly Mock<IMediaDurationProvider> _durationProvider = new();

    public SourceSelectionRuntimeTests()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "episode.mkv"), string.Empty);
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task ResolveAsync_WithoutProvider_KeepsTheFixedCheck()
    {
        var sparseTrack = ExtractedTrack(entries: 46);

        var runtime = await SourceSelectionRuntime.ResolveAsync(null, Media(), [sparseTrack]);

        Assert.Null(runtime);
    }

    [Fact]
    public async Task ResolveAsync_WithExtractedSparseTrackOnShortMedia_ReturnsTheRuntime()
    {
        var sparseTrack = ExtractedTrack(entries: 46);
        SetRuntime(210);

        var runtime = await SourceSelectionRuntime.ResolveAsync(_durationProvider.Object, Media(), [sparseTrack]);

        Assert.Equal(210, runtime);
    }

    [Theory]
    [InlineData(1200.0)]
    [InlineData(1500.0)]
    [InlineData(7200.0)]
    public async Task ResolveAsync_ForLongMediaWithAShortTrack_ReturnsTheRuntime(double durationSeconds)
    {
        // The translation job refuses tracks by runtime. Without the runtime here, selection accepts
        // a track the job refuses, and the media is queued again every night.
        var sparseTrack = ExtractedTrack(entries: 60);
        SetRuntime(durationSeconds);

        var runtime = await SourceSelectionRuntime.ResolveAsync(_durationProvider.Object, Media(), [sparseTrack]);

        Assert.Equal(durationSeconds, runtime);
    }

    [Fact]
    public async Task ResolveAsync_UsesTheStoredCountAfterTheExtractedCopyIsGone()
    {
        var measuredTrack = new EmbeddedSubtitle
        {
            Language = "eng", CodecName = "subrip", IsTextBased = true, EntryCount = 46
        };
        SetRuntime(210);

        Assert.Equal(210, await SourceSelectionRuntime.ResolveAsync(_durationProvider.Object, Media(), [measuredTrack]));
    }

    [Fact]
    public async Task ResolveAsync_WithUnknownRuntime_KeepsTheFixedCheck()
    {
        var sparseTrack = ExtractedTrack(entries: 46);
        SetRuntime(null);

        var runtime = await SourceSelectionRuntime.ResolveAsync(_durationProvider.Object, Media(), [sparseTrack]);

        Assert.Null(runtime);
    }

    [Fact]
    public async Task ResolveAsync_WhenNoCandidateIsKnownToBeShort_DoesNotProbeTheMedia()
    {
        var fullTrack = ExtractedTrack(entries: 100);
        var notExtractedTrack = new EmbeddedSubtitle { StreamIndex = 1, Language = "eng", CodecName = "subrip", IsTextBased = true };

        var runtime = await SourceSelectionRuntime.ResolveAsync(
            _durationProvider.Object,
            Media(),
            [fullTrack, notExtractedTrack]);

        Assert.Null(runtime);
        _durationProvider.Verify(
            provider => provider.GetDurationSecondsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ResolveAsync_WhenTheMediaFileIsMissing_DoesNotProbe()
    {
        var sparseTrack = ExtractedTrack(entries: 46);
        var missingMedia = new Movie
        {
            Id = 1,
            RadarrId = 1,
            Title = "Missing",
            Path = _directory,
            FileName = "not-there",
            DateAdded = DateTime.UtcNow
        };

        var runtime = await SourceSelectionRuntime.ResolveAsync(_durationProvider.Object, missingMedia, [sparseTrack]);

        Assert.Null(runtime);
        _durationProvider.Verify(
            provider => provider.GetDurationSecondsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    private void SetRuntime(double? durationSeconds)
    {
        _durationProvider
            .Setup(provider => provider.GetDurationSecondsAsync(
                Path.Combine(_directory, "episode.mkv"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(durationSeconds);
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

    private EmbeddedSubtitle ExtractedTrack(int entries)
    {
        var path = Path.Combine(_directory, $"track-{entries}.srt");
        File.WriteAllText(path, TargetDialogueFloorTests.BuildSrt(entries));
        return new EmbeddedSubtitle
        {
            StreamIndex = 0,
            Language = "eng",
            CodecName = "subrip",
            IsTextBased = true,
            IsExtracted = true,
            ExtractedPath = path
        };
    }
}
