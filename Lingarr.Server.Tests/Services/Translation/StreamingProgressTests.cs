using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Lingarr.Server.Services.Translation.Streaming;
using Xunit;

namespace Lingarr.Server.Tests.Services.Translation;

public class StreamingProgressTests
{
    [Fact]
    public void Current_WithoutAScope_IsNull()
    {
        Assert.Null(StreamingProgress.Current);
    }

    [Fact]
    public void Begin_MakesTheSinkCurrentUntilDisposed()
    {
        var sink = new InlineProgress<int>(_ => { });

        using (StreamingProgress.Begin(sink))
        {
            Assert.Same(sink, StreamingProgress.Current);
        }

        Assert.Null(StreamingProgress.Current);
    }

    [Fact]
    public void Begin_NestedScopesRestoreTheOuterSink()
    {
        var outer = new InlineProgress<int>(_ => { });
        var inner = new InlineProgress<int>(_ => { });

        using (StreamingProgress.Begin(outer))
        {
            using (StreamingProgress.Begin(inner))
            {
                Assert.Same(inner, StreamingProgress.Current);
            }

            Assert.Same(outer, StreamingProgress.Current);
        }
    }

    [Fact]
    public void Begin_WithANullSink_LeavesTheOuterScopeInPlace()
    {
        var outer = new InlineProgress<int>(_ => { });

        using (StreamingProgress.Begin(outer))
        {
            using (StreamingProgress.Begin(null))
            {
                Assert.Same(outer, StreamingProgress.Current);
            }

            Assert.Same(outer, StreamingProgress.Current);
        }
    }

    [Fact]
    public void Dispose_CalledTwice_DoesNotClobberALaterScope()
    {
        var first = new InlineProgress<int>(_ => { });
        var second = new InlineProgress<int>(_ => { });

        var firstScope = StreamingProgress.Begin(first);
        firstScope.Dispose();
        using (StreamingProgress.Begin(second))
        {
            firstScope.Dispose();

            Assert.Same(second, StreamingProgress.Current);
        }
    }

    [Fact]
    public async Task Current_IsSeenByCodeAwaitedFromInsideTheScope()
    {
        var sink = new InlineProgress<int>(_ => { });

        using (StreamingProgress.Begin(sink))
        {
            var seen = await Task.Run(async () =>
            {
                await Task.Delay(5);
                return StreamingProgress.Current;
            });

            Assert.Same(sink, seen);
        }
    }

    [Fact]
    public async Task Current_IsGoneForTheCallerOnceAnAsyncMethodThatOpenedTheScopeHasFinished()
    {
        await OpenAScopeAndYield();

        Assert.Null(StreamingProgress.Current);
    }

    [Fact]
    public async Task Scopes_AreIsolatedBetweenParallelFlows()
    {
        var seenByEach = new List<(int Expected, IProgress<int>? Seen, IProgress<int> Own)>();

        async Task Flow(int id)
        {
            var own = new InlineProgress<int>(_ => { });
            using (StreamingProgress.Begin(own))
            {
                await Task.Delay(10 + id);
                await Task.Yield();
                lock (seenByEach) seenByEach.Add((id, StreamingProgress.Current, own));
            }
        }

        await Task.WhenAll(Flow(1), Flow(2), Flow(3), Flow(4));

        Assert.Equal(4, seenByEach.Count);
        Assert.All(seenByEach, entry => Assert.Same(entry.Own, entry.Seen));
    }

    [Fact]
    public async Task AStreamRead_InsideAScope_ReportsToTheScopesSink()
    {
        var reports = new List<int>();
        var sink = new InlineProgress<int>(count => reports.Add(count));
        var body =
            "data: " + """{"choices":[{"delta":{"content":"{\"translations\":[{\"position\":1,\"line\":\"A\"},"}}]}""" + "\n\n" +
            "data: " + """{"choices":[{"delta":{"content":"{\"position\":2,\"line\":\"B\"}]}"}}]}""" + "\n\n" +
            "data: [DONE]\n\n";
        using var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body))
        };

        using (StreamingProgress.Begin(sink))
        {
            await OpenAiStreamAccumulator.AccumulateAsync(response, CancellationToken.None);
        }

        Assert.Equal([1, 2], reports);
    }

    [Fact]
    public async Task AStreamRead_OutsideAnyScope_ReportsNothingAndStillReturnsTheContent()
    {
        var body =
            "data: " + """{"choices":[{"delta":{"content":"[{\"position\":1}]"}}]}""" + "\n\n" +
            "data: [DONE]\n\n";
        using var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body))
        };

        var result = await OpenAiStreamAccumulator.AccumulateAsync(response, CancellationToken.None);

        Assert.Equal("""[{"position":1}]""", result.Content);
    }

    [Fact]
    public async Task AnExplicitSink_TakesPrecedenceOverTheScope()
    {
        var ambient = new List<int>();
        var explicitReports = new List<int>();
        var body =
            "data: " + """{"choices":[{"delta":{"content":"[{\"position\":1}]"}}]}""" + "\n\n" +
            "data: [DONE]\n\n";
        using var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body))
        };

        using (StreamingProgress.Begin(new InlineProgress<int>(count => ambient.Add(count))))
        {
            await OpenAiStreamAccumulator.AccumulateAsync(
                response,
                CancellationToken.None,
                new InlineProgress<int>(count => explicitReports.Add(count)));
        }

        Assert.Empty(ambient);
        Assert.Equal([1], explicitReports);
    }

    private static async Task OpenAScopeAndYield()
    {
        using (StreamingProgress.Begin(new InlineProgress<int>(_ => { })))
        {
            await Task.Yield();
            Assert.NotNull(StreamingProgress.Current);
        }
    }
}
