using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lingarr.Server.Services.Subtitle;
using Xunit;

namespace Lingarr.Server.Tests.Services.Subtitle;

public sealed class SubtitleOcrCoverageTests : IDisposable
{
    private readonly string _path = Path.GetTempFileName();

    public void Dispose() => File.Delete(_path);

    [Theory]
    [InlineData("00:04:17,000", "00:23:46.120000000", true)]  // stopped after a fifth of the episode
    [InlineData("00:23:40,000", "00:23:46.120000000", false)]
    [InlineData("01:49:39,000", "01:56:06.000000000", false)] // the last few images were unreadable
    [InlineData("00:04:17,000", null, false)]                 // unknown length: nothing to compare with
    [InlineData("00:04:17,000", "garbage", false)]
    public void StopsEarly_ComparesTheLastCueWithTheTrack(string lastCue, string? durationTag, bool expected)
    {
        File.WriteAllText(_path, $"1\n00:00:01,000 --> 00:00:02,000\nOne\n\n2\n00:00:03,000 --> {lastCue}\nTwo\n");

        Assert.Equal(expected, SubtitleOcrCoverage.StopsEarly(
            _path, SubtitleOcrCoverage.ParseTrackEnd(durationTag), out _));
    }

    [Fact]
    public void StopsEarly_WithoutCues_LeavesItToTheQualityCheck()
    {
        File.WriteAllText(_path, string.Empty);

        Assert.False(SubtitleOcrCoverage.StopsEarly(_path, TimeSpan.FromMinutes(20), out _));
    }
}
