using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lingarr.Server.Services.Translation.Streaming;
using Xunit;

namespace Lingarr.Server.Tests.Services.Translation;

public class StreamedProgressPublisherTests
{
    private static readonly TimeSpan Spacing = TimeSpan.FromMilliseconds(40);

    [Fact]
    public async Task Report_PublishesRisingValuesInOrder()
    {
        var published = new List<int>();
        await using (var publisher = new StreamedProgressPublisher(percent => Record(published, percent), Spacing))
        {
            publisher.Report(10);
            await WaitUntil(() => Count(published) == 1);
            publisher.Report(20);
            await WaitUntil(() => Count(published) == 2);
            publisher.Report(30);
            await WaitUntil(() => Count(published) == 3);
        }

        Assert.Equal([10, 20, 30], published);
    }

    [Fact]
    public async Task Report_IgnoresValuesThatDoNotBeatTheHighestSoFar()
    {
        var published = new List<int>();
        await using (var publisher = new StreamedProgressPublisher(percent => Record(published, percent), Spacing))
        {
            publisher.Report(50);
            publisher.Report(30);
            publisher.Report(50);
            await WaitUntil(() => Count(published) == 1);
            publisher.Report(20);
            await Task.Delay(Spacing * 4);
        }

        Assert.Equal([50], published);
    }

    [Fact]
    public async Task Report_MergesValuesArrivingWhileWaitingIntoOnePublishOfTheNewest()
    {
        var published = new List<int>();
        await using (var publisher = new StreamedProgressPublisher(percent => Record(published, percent), Spacing))
        {
            for (var percent = 1; percent <= 60; percent++)
            {
                publisher.Report(percent);
            }

            await WaitUntil(() => Count(published) >= 1);
            await Task.Delay(Spacing * 3);
        }

        Assert.Equal([60], published);
    }

    [Fact]
    public async Task Publish_NeverRunsTwoAtOnceAndNeverOutOfOrder()
    {
        var published = new List<int>();
        var running = 0;
        var overlapped = false;
        async Task SlowPublish(int percent)
        {
            if (Interlocked.Increment(ref running) > 1)
            {
                overlapped = true;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(30));
            await Record(published, percent);
            Interlocked.Decrement(ref running);
        }

        await using (var publisher = new StreamedProgressPublisher(SlowPublish, TimeSpan.FromMilliseconds(5)))
        {
            for (var percent = 1; percent <= 40; percent++)
            {
                publisher.Report(percent);
                await Task.Delay(8);
            }

            await WaitUntil(() => Count(published) > 0 && Snapshot(published).Last() >= 38);
        }

        Assert.False(overlapped, "Two publishes ran at the same time.");
        Assert.Equal(published.OrderBy(percent => percent).ToList(), published);
    }

    [Fact]
    public async Task FirstPublish_WaitsOutTheSpacingFromCreation()
    {
        var published = new List<int>();
        var clock = Stopwatch.StartNew();
        TimeSpan? firstPublishAt = null;
        await using (var publisher = new StreamedProgressPublisher(
                         percent =>
                         {
                             firstPublishAt ??= clock.Elapsed;
                             return Record(published, percent);
                         },
                         Spacing))
        {
            publisher.Report(5);
            await WaitUntil(() => Count(published) == 1);
        }

        Assert.NotNull(firstPublishAt);
        Assert.True(
            firstPublishAt!.Value >= Spacing - TimeSpan.FromMilliseconds(5),
            $"Published after {firstPublishAt.Value.TotalMilliseconds:N0} ms, before the {Spacing.TotalMilliseconds:N0} ms spacing passed.");
    }

    [Fact]
    public async Task Publishes_AreNeverCloserTogetherThanTheSpacing()
    {
        var times = new List<TimeSpan>();
        var clock = Stopwatch.StartNew();
        await using (var publisher = new StreamedProgressPublisher(
                         percent =>
                         {
                             lock (times) times.Add(clock.Elapsed);
                             return Task.CompletedTask;
                         },
                         Spacing))
        {
            for (var percent = 1; percent <= 12; percent++)
            {
                publisher.Report(percent);
                await Task.Delay(15);
            }

            await Task.Delay(Spacing * 2);
        }

        Assert.True(times.Count >= 3, $"Expected several publishes, got {times.Count}.");
        for (var index = 1; index < times.Count; index++)
        {
            var gap = times[index] - times[index - 1];
            Assert.True(
                gap >= Spacing - TimeSpan.FromMilliseconds(5),
                $"Publishes {index - 1} and {index} were {gap.TotalMilliseconds:N0} ms apart.");
        }
    }

    [Fact]
    public async Task DisposeAsync_DropsValuesThatWereReportedButNotYetPublished()
    {
        var published = new List<int>();
        var publisher = new StreamedProgressPublisher(percent => Record(published, percent), TimeSpan.FromSeconds(30));

        publisher.Report(40);
        await publisher.DisposeAsync();
        await Task.Delay(50);

        Assert.Empty(published);
    }

    [Fact]
    public async Task DisposeAsync_WaitsForAPublishAlreadyUnderWay()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = false;
        var publisher = new StreamedProgressPublisher(
            async _ =>
            {
                started.SetResult();
                await release.Task;
                finished = true;
            },
            TimeSpan.FromMilliseconds(1));

        publisher.Report(10);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var disposing = publisher.DisposeAsync().AsTask();

        await Task.Delay(100);
        Assert.False(disposing.IsCompleted, "Dispose returned while a publish was still running.");

        release.SetResult();
        await disposing.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(finished);
    }

    [Fact]
    public async Task DisposeAsync_AfterAPublish_WaitsOutTheSpacingSoTheNextUpdateIsNotDropped()
    {
        var published = new List<int>();
        var spacing = TimeSpan.FromMilliseconds(150);
        var publisher = new StreamedProgressPublisher(percent => Record(published, percent), spacing);

        publisher.Report(10);
        await WaitUntil(() => Count(published) == 1, TimeSpan.FromSeconds(5));
        var sincePublish = Stopwatch.StartNew();
        await publisher.DisposeAsync();

        Assert.True(
            sincePublish.Elapsed >= spacing - TimeSpan.FromMilliseconds(30) - TimeSpan.FromMilliseconds(5),
            $"Dispose returned {sincePublish.Elapsed.TotalMilliseconds:N0} ms after the publish.");
    }

    [Fact]
    public async Task DisposeAsync_WhenNothingWasPublished_ReturnsAtOnce()
    {
        var publisher = new StreamedProgressPublisher(_ => Task.CompletedTask, TimeSpan.FromSeconds(30));

        var disposing = Stopwatch.StartNew();
        await publisher.DisposeAsync();

        Assert.True(disposing.Elapsed < TimeSpan.FromSeconds(2), $"Dispose took {disposing.Elapsed.TotalMilliseconds:N0} ms.");
    }

    [Fact]
    public async Task Report_AfterDispose_PublishesNothing()
    {
        var published = new List<int>();
        var publisher = new StreamedProgressPublisher(percent => Record(published, percent), Spacing);
        await publisher.DisposeAsync();

        publisher.Report(70);
        await Task.Delay(Spacing * 3);

        Assert.Empty(published);
    }

    [Fact]
    public async Task DisposeAsync_CalledTwice_IsHarmless()
    {
        var publisher = new StreamedProgressPublisher(_ => Task.CompletedTask, Spacing);

        await publisher.DisposeAsync();
        await publisher.DisposeAsync();
    }

    private static Task Record(List<int> published, int percent)
    {
        lock (published) published.Add(percent);
        return Task.CompletedTask;
    }

    private static int Count(List<int> published)
    {
        lock (published) return published.Count;
    }

    private static List<int> Snapshot(List<int> published)
    {
        lock (published) return [.. published];
    }

    private static async Task WaitUntil(Func<bool> condition, TimeSpan? timeout = null)
    {
        var deadline = Stopwatch.StartNew();
        var limit = timeout ?? TimeSpan.FromSeconds(5);
        while (!condition())
        {
            Assert.True(deadline.Elapsed < limit, "Timed out waiting for the publisher.");
            await Task.Delay(5);
        }
    }
}
