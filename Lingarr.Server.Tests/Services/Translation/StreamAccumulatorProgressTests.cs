using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Lingarr.Server.Services.Translation.Streaming;
using Xunit;

namespace Lingarr.Server.Tests.Services.Translation;

/// <summary>
/// The stream readers must report each translated line while the provider is still sending, not once
/// the whole response is in. Each test sends one line, waits for its report, and only then sends the rest.
/// </summary>
public class StreamAccumulatorProgressTests
{
    private const string FirstLine = """{"translations":[{"position":1,"line":"One"}""";
    private const string SecondLine = """,{"position":2,"line":"Two"}""";
    private const string ThirdLine = """,{"position":3,"line":"Three"}]}""";

    public static TheoryData<string> Providers => new() { "openai", "anthropic", "gemini" };

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task AccumulateAsync_ReportsEachLineWhileTheStreamIsStillOpen(string provider)
    {
        await using var stream = new ChunkedStream();
        using var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(stream) };
        var reports = new List<int>();
        var firstLineReported = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var progress = new CallbackProgress(count =>
        {
            lock (reports) reports.Add(count);
            if (count == 1) firstLineReported.TrySetResult();
        });

        var accumulating = Accumulate(provider, response, progress);
        stream.Send(EventFor(provider, FirstLine));

        var reportedEarly = await Task.WhenAny(firstLineReported.Task, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.True(
            ReferenceEquals(reportedEarly, firstLineReported.Task),
            "The first line was not reported while the stream was still open.");

        stream.Send(EventFor(provider, SecondLine));
        stream.Send(EventFor(provider, ThirdLine));
        stream.Send(EndOfStream(provider));
        stream.Finish();
        var content = await accumulating.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(FirstLine + SecondLine + ThirdLine, content);
        lock (reports) Assert.Equal([1, 2, 3], reports);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task AccumulateAsync_WithoutAProgressSink_ReturnsTheSameContent(string provider)
    {
        await using var stream = new ChunkedStream();
        using var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(stream) };

        var accumulating = Accumulate(provider, response, progress: null);
        stream.Send(EventFor(provider, FirstLine));
        stream.Send(EventFor(provider, SecondLine));
        stream.Send(EventFor(provider, ThirdLine));
        stream.Send(EndOfStream(provider));
        stream.Finish();

        Assert.Equal(FirstLine + SecondLine + ThirdLine, await accumulating.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    private static async Task<string> Accumulate(string provider, HttpResponseMessage response, IProgress<int>? progress)
    {
        switch (provider)
        {
            case "openai":
                return (await OpenAiStreamAccumulator.AccumulateAsync(response, CancellationToken.None, progress)).Content;
            case "anthropic":
                return (await AnthropicStreamAccumulator.AccumulateAsync(response, CancellationToken.None, progress)).Content;
            default:
                return (await GeminiStreamAccumulator.AccumulateAsync(response, CancellationToken.None, progress)).Content;
        }
    }

    private static string EventFor(string provider, string fragment) => provider switch
    {
        "openai" => "data: " + JsonSerializer.Serialize(
            new { choices = new[] { new { delta = new { content = fragment } } } }) + "\n\n",
        "anthropic" => "event: content_block_delta\ndata: " + JsonSerializer.Serialize(
            new { type = "content_block_delta", delta = new { type = "input_json_delta", partial_json = fragment } }) + "\n\n",
        _ => "data: " + JsonSerializer.Serialize(
            new { candidates = new[] { new { content = new { parts = new[] { new { text = fragment } } } } } }) + "\n\n"
    };

    private static string EndOfStream(string provider) => provider switch
    {
        "openai" => "data: [DONE]\n\n",
        "anthropic" => "event: message_stop\ndata: {\"type\":\"message_stop\"}\n\n",
        _ => string.Empty
    };

    private sealed class CallbackProgress(Action<int> onReport) : IProgress<int>
    {
        public void Report(int value) => onReport(value);
    }

    /// <summary>A response body the test feeds by hand, so it controls exactly what has arrived.</summary>
    private sealed class ChunkedStream : Stream
    {
        private readonly Channel<byte[]> _chunks = Channel.CreateUnbounded<byte[]>();
        private byte[] _current = [];
        private int _offset;

        public void Send(string text)
        {
            if (text.Length > 0) _chunks.Writer.TryWrite(Encoding.UTF8.GetBytes(text));
        }

        public void Finish() => _chunks.Writer.TryComplete();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            while (_offset >= _current.Length)
            {
                if (!await _chunks.Reader.WaitToReadAsync(cancellationToken)) return 0;
                if (!_chunks.Reader.TryRead(out var next)) continue;
                _current = next;
                _offset = 0;
            }

            var count = Math.Min(buffer.Length, _current.Length - _offset);
            _current.AsMemory(_offset, count).CopyTo(buffer);
            _offset += count;
            return count;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
