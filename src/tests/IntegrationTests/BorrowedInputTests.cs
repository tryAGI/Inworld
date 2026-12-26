using System.Net;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;

namespace Inworld.IntegrationTests;

[TestClass]
public sealed class BorrowedInputTests
{

    private static TranscribeRequest PlaceholderRequest() => new()
    {
        TranscribeConfig = new TranscribeConfig
        {
            ModelId = "inworld-stt-1",
            AudioEncoding = SttAudioEncoding.AutoDetect,
        },
        AudioData = new AudioData { Content = [] },
    };

    private static HttpResponseMessage TranscribeResponse() => new(HttpStatusCode.OK)
    {
        Content = new StringContent(
            """{"transcription":{"transcript":"hello"}}""",
            Encoding.UTF8,
            "application/json"),
    };

    [TestMethod]
    public async Task TranscribeAudio_BorrowedAudio_SendsExactBase64Content()
    {
        var backing = new byte[200_011];
        for (var i = 0; i < backing.Length; i++)
        {
            backing[i] = (byte)(i * 17 % 241);
        }

        ReadOnlyMemory<byte> audio = backing.AsMemory(7, 150_001);
        string? body = null;
        long? contentLength = null;
        Uri? requestUri = null;
        var handler = new StubHandler(async request =>
        {
            requestUri = request.RequestUri;
            contentLength = request.Content!.Headers.ContentLength;
            body = await request.Content.ReadAsStringAsync();
            return TranscribeResponse();
        });
        using var httpClient = new HttpClient(handler);
        using var client = new InworldClient("test-key", httpClient);

        var response = await client.SpeechToText.TranscribeAudioAsync(
            PlaceholderRequest(), audio);

        response.Transcription!.Transcript.Should().Be("hello");
        requestUri!.AbsolutePath.Should().Be("/stt/v1/transcribe");
        body.Should().NotBeNull();
        contentLength.Should().Be(Encoding.UTF8.GetByteCount(body!));
        using var document = JsonDocument.Parse(body!);
        var content = document.RootElement
            .GetProperty("audioData")
            .GetProperty("content")
            .GetString()!;
        Convert.FromBase64String(content).Should().Equal(audio.ToArray());
    }

    [TestMethod]
    public async Task TranscribeAudio_BorrowedAudio_NonEmptyPlaceholder_Throws()
    {
        var handler = new StubHandler(_ => Task.FromResult(TranscribeResponse()));
        using var httpClient = new HttpClient(handler);
        using var client = new InworldClient("test-key", httpClient);
        var request = PlaceholderRequest();
        request.AudioData.Content = [1, 2, 3];

        Func<Task> act = async () => await client.SpeechToText.TranscribeAudioAsync(
            request, new byte[] { 9, 9, 9 }.AsMemory());

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [TestMethod]
    public async Task TranscribeAudio_BorrowedAudio_ErrorResponse_ThrowsApiException()
    {
        var handler = new StubHandler(async request =>
        {
            _ = await request.Content!.ReadAsStringAsync();
            return new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent("""{"error":"bad audio"}"""),
            };
        });
        using var httpClient = new HttpClient(handler);
        using var client = new InworldClient("test-key", httpClient);

        Func<Task> act = async () => await client.SpeechToText.TranscribeAudioAsync(
            PlaceholderRequest(), new byte[] { 9, 9, 9 }.AsMemory());

        var exception = await act.Should().ThrowAsync<ApiException>();
        exception.Which.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [TestMethod]
    public async Task TranscribeAudio_BorrowedAudio_AllocationGuard_OneMiB()
    {
        var audio = new byte[1024 * 1024];
        for (var i = 0; i < audio.Length; i++)
        {
            audio[i] = (byte)(i % 251);
        }

        long receivedBytes = 0;
        var handler = new StubHandler(async request =>
        {
            await request.Content!.CopyToAsync(new CountingStream(
                count => receivedBytes += count));
            return TranscribeResponse();
        });
        using var httpClient = new HttpClient(handler);
        using var client = new InworldClient("test-key", httpClient);

        for (var i = 0; i < 3; i++)
        {
            await client.SpeechToText.TranscribeAudioAsync(
                PlaceholderRequest(), audio.AsMemory());
        }

        const int iterations = 10;
        var before = GC.GetTotalAllocatedBytes(precise: true);
        for (var i = 0; i < iterations; i++)
        {
            await client.SpeechToText.TranscribeAudioAsync(
                PlaceholderRequest(), audio.AsMemory());
        }

        var allocatedPerOp = (GC.GetTotalAllocatedBytes(precise: true) - before) / iterations;
        Console.WriteLine(
            $"TranscribeAudio borrowed 1 MiB audio: {allocatedPerOp} B/op, " +
            $"body bytes per op: {receivedBytes / (iterations + 3)}");
        allocatedPerOp.Should().BeLessThan(64 * 1024);
    }


    private sealed class StubHandler(
        Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
            => respond(request);
    }

    private sealed class CountingStream(Action<long> onWrite) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
            => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin)
            => throw new NotSupportedException();

        public override void SetLength(long value)
            => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
            => onWrite(count);

        public override void Write(ReadOnlySpan<byte> buffer)
            => onWrite(buffer.Length);

        public override ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            onWrite(buffer.Length);
            return ValueTask.CompletedTask;
        }
    }
}
