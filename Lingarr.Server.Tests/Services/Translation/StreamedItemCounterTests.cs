using System;
using System.Collections.Generic;
using Lingarr.Server.Services.Translation.Streaming;
using Xunit;

namespace Lingarr.Server.Tests.Services.Translation;

public class StreamedItemCounterTests
{
    private const string WrappedBatch =
        """{"translations":[{"position":1,"sourceKey":"a1","line":"Hello"},{"position":2,"line":"Say \"hi\" {now} [ok]"},{"position":3,"line":"back\\slash\\"}]}""";

    private const string BareArray =
        """[{"position":1,"line":"Hello"},{"position":2,"line":"World"}]""";

    [Theory]
    [InlineData(WrappedBatch, 3)]
    [InlineData(BareArray, 2)]
    public void Count_AfterTheWholeResponse_IsTheNumberOfItems(string response, int expected)
    {
        var counter = new StreamedItemCounter();

        counter.Append(response);

        Assert.Equal(expected, counter.Count);
    }

    [Fact]
    public void Count_DoesNotIncludeAnItemThatIsStillStreaming()
    {
        var counter = new StreamedItemCounter();

        counter.Append("""{"translations":[{"position":1,"line":"One"},{"position":2,"line":"Tw""");

        Assert.Equal(1, counter.Count);
    }

    [Fact]
    public void Count_IgnoresBracesAndQuotesInsideSubtitleText()
    {
        var counter = new StreamedItemCounter();

        counter.Append("""[{"position":1,"line":"} , { \" ] [ \\"},{"position":2,"line":"x"}]""");

        Assert.Equal(2, counter.Count);
    }

    [Fact]
    public void Count_CountsAnItemOnceWhateverItContains()
    {
        var counter = new StreamedItemCounter();

        // Nested objects and arrays inside an item are part of that item.
        counter.Append("""[{"position":1,"meta":{"a":1},"alts":[{"b":2},{"c":3}]},{"position":2}]""");

        Assert.Equal(2, counter.Count);
    }

    [Fact]
    public void Count_SkipsProseAndCodeFencesAroundTheJson()
    {
        var counter = new StreamedItemCounter();

        counter.Append("Here you go:\n```json\n");
        counter.Append("""[{"position":1,"line":"Hello"}]""");
        counter.Append("\n```");

        Assert.Equal(1, counter.Count);
    }

    [Theory]
    [InlineData(WrappedBatch)]
    [InlineData(BareArray)]
    public void Count_IsTheSameWhereverTheResponseIsCutInTwo(string response)
    {
        var expected = CountAtOnce(response);

        for (var cut = 0; cut <= response.Length; cut++)
        {
            var counter = new StreamedItemCounter();
            counter.Append(response[..cut]);
            counter.Append(response[cut..]);

            Assert.True(expected == counter.Count, $"Cut at {cut} gave {counter.Count}, expected {expected}");
        }
    }

    [Theory]
    [InlineData(WrappedBatch)]
    [InlineData(BareArray)]
    public void Count_IsTheSameForAnyChunkingOfTheResponse(string response)
    {
        var expected = CountAtOnce(response);
        var random = new Random(20261218);

        for (var attempt = 0; attempt < 200; attempt++)
        {
            var counter = new StreamedItemCounter();
            for (var start = 0; start < response.Length;)
            {
                var length = Math.Min(random.Next(1, 9), response.Length - start);
                counter.Append(response.Substring(start, length));
                start += length;
            }

            Assert.Equal(expected, counter.Count);
        }
    }

    [Fact]
    public void Progress_ReportsEachNewCountOnceAndInOrder()
    {
        var progress = new RecordingProgress();
        var counter = new StreamedItemCounter(progress);

        foreach (var character in WrappedBatch)
        {
            counter.Append(character.ToString());
        }

        Assert.Equal([1, 2, 3], progress.Reports);
    }

    [Fact]
    public void Progress_ReportsOnceWhenOneChunkFinishesSeveralItems()
    {
        var progress = new RecordingProgress();
        var counter = new StreamedItemCounter(progress);

        counter.Append(BareArray);

        Assert.Equal([2], progress.Reports);
    }

    [Fact]
    public void Progress_StaysSilentUntilAnItemFinishes()
    {
        var progress = new RecordingProgress();
        var counter = new StreamedItemCounter(progress);

        counter.Append("""{"translations":[{"position":1,"line":"Hel""");

        Assert.Empty(progress.Reports);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Append_NothingChangesNothing(string? text)
    {
        var progress = new RecordingProgress();
        var counter = new StreamedItemCounter(progress);

        counter.Append(text);

        Assert.Equal(0, counter.Count);
        Assert.Empty(progress.Reports);
    }

    [Fact]
    public void Count_SurvivesMalformedInputWithoutThrowing()
    {
        var counter = new StreamedItemCounter();

        counter.Append("}}]] ]{ \"unterminated [ {");
        counter.Append("""[{"position":1}]""");

        Assert.True(counter.Count >= 0);
    }

    private static int CountAtOnce(string response)
    {
        var counter = new StreamedItemCounter();
        counter.Append(response);
        return counter.Count;
    }

    private sealed class RecordingProgress : IProgress<int>
    {
        public List<int> Reports { get; } = [];

        public void Report(int value) => Reports.Add(value);
    }
}
