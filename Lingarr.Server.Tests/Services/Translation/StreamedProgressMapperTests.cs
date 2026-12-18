using System;
using System.Threading.Tasks;
using Lingarr.Server.Services.Translation.Streaming;
using Xunit;

namespace Lingarr.Server.Tests.Services.Translation;

public class StreamedProgressMapperTests
{
    [Theory]
    [InlineData(0, 0, 0.0)]
    [InlineData(0, 10, 0.0)]
    [InlineData(4, 10, 0.4)]
    [InlineData(10, 10, 1.0)]
    [InlineData(14, 10, 1.0)]
    [InlineData(-3, 10, 0.0)]
    public void ToBatchFraction_IsTheShareReceivedAndStopsAtOne(int received, int expected, double fraction)
    {
        Assert.Equal(fraction, StreamedProgressMapper.ToBatchFraction(received, expected), precision: 6);
    }

    [Theory]
    [InlineData(0, 0.0, 110, 440, false, 0)]
    [InlineData(0, 0.5, 110, 440, false, 12)]
    [InlineData(110, 0.5, 110, 440, false, 37)]
    [InlineData(330, 0.5, 110, 440, false, 87)]
    [InlineData(0, 0.5, 110, 440, true, 11)]
    public void ToPercent_PlacesPartOfABatchBetweenItsNeighbours(
        int processedBefore, double fraction, int batchSize, int total, bool deferred, int expected)
    {
        Assert.Equal(expected, StreamedProgressMapper.ToPercent(processedBefore, fraction, batchSize, total, deferred));
    }

    [Theory]
    [InlineData(0, 110, 440, false)]
    [InlineData(110, 110, 440, false)]
    [InlineData(330, 110, 440, true)]
    [InlineData(0, 7, 23, false)]
    [InlineData(14, 9, 23, true)]
    public void ToPercent_ForAFullyReceivedBatch_MatchesTheValueTheBatchIsGivenAfterwards(
        int processedBefore, int batchSize, int total, bool deferred)
    {
        // The exact arithmetic SubtitleTranslationService uses once the batch is validated and saved.
        var progressBase = (double)(processedBefore + batchSize) / total;
        var authoritative = deferred
            ? progressBase * StreamedProgressMapper.DeferredRepairProgressShare
            : progressBase;
        var authoritativePercent = (int)(authoritative * 100);

        var streamed = StreamedProgressMapper.ToPercent(processedBefore, 1.0, batchSize, total, deferred);

        Assert.Equal(Math.Min(authoritativePercent, StreamedProgressMapper.HighestStreamedPercent), streamed);
    }

    [Fact]
    public void ToPercent_NeverReachesOneHundred()
    {
        Assert.Equal(99, StreamedProgressMapper.ToPercent(0, 1.0, 5, 5, usesDeferredRepair: false));
        Assert.Equal(99, StreamedProgressMapper.ToPercent(90, 5.0, 10, 100, usesDeferredRepair: false));
    }

    [Fact]
    public void ToPercent_RisesWithTheFractionReceived()
    {
        var previous = -1;
        for (var step = 0; step <= 100; step++)
        {
            var percent = StreamedProgressMapper.ToPercent(220, step / 100.0, 110, 440, false);
            Assert.True(percent >= previous, $"Dropped from {previous} to {percent} at step {step}.");
            previous = percent;
        }
    }

    [Fact]
    public void ToPercent_AtTheStartOfABatch_IsNeverBelowTheEndOfThePreviousOne()
    {
        for (var batch = 1; batch < 4; batch++)
        {
            var endOfPrevious = StreamedProgressMapper.ToPercent((batch - 1) * 110, 1.0, 110, 440, false);
            var startOfThis = StreamedProgressMapper.ToPercent(batch * 110, 0.0, 110, 440, false);
            Assert.True(startOfThis >= endOfPrevious, $"Batch {batch} started at {startOfThis}, previous ended at {endOfPrevious}.");
        }
    }

    [Theory]
    [InlineData(-0.5)]
    [InlineData(2.5)]
    public void ToPercent_ClampsAFractionOutsideZeroToOne(double fraction)
    {
        var percent = StreamedProgressMapper.ToPercent(0, fraction, 10, 20, false);

        Assert.InRange(percent, 0, 50);
    }

    [Fact]
    public void ToPercent_WithNothingToTranslate_IsZero()
    {
        Assert.Equal(0, StreamedProgressMapper.ToPercent(0, 1.0, 0, 0, false));
    }
}
