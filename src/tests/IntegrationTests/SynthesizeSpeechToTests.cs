#nullable enable

using System.Buffers;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Inworld.IntegrationTests;

[TestClass]
public sealed class SynthesizeSpeechToTests
{
    private static SynthesizeSpeechRequest Request() => new()
    {
        Text = "Hello",
        VoiceId = "Sarah",
        ModelId = InworldTtsModels.RealtimeTts2,
    };

    [TestMethod]
    public async Task Sink_DecodesLargeAudioInChunksAndPreservesMetadata()
    {
        var audio = new byte[200_003];
        for (var i = 0; i < audio.Length; i++)
        {
            audio[i] = (byte)(i * 31 + i / 251);
        }

        var payload =
            "{\"unknown\":{\"nested\":[\"}audioContent\\\"\",{\"deep\":true}]}," +
            "\"timestampInfo\":{\"wordAlignment\":{\"words\":[\"Hello\"],\"wordStartTimeSeconds\":[0],\"wordEndTimeSeconds\":[0.5]}}," +
            "\"audioContent\":\"" + Convert.ToBase64String(audio) + "\"," +
            "\"usage\":{\"processedCharactersCount\":5,\"modelId\":\"inworld-tts-2\"}}";
        using var handler = new FakeHandler(payload, chunkSize: 997);
        using var http = new HttpClient(handler);
        using var client = new InworldClient("portal-key", httpClient: http);
        var destination = new RecordingBufferWriter();

        var result = await client.TextToSpeech.SynthesizeSpeechToAsync(Request(), destination);

        handler.Uri!.AbsolutePath.Should().Be("/tts/v1/voice");
        handler.Authorization.Should().Be("Basic portal-key");
        JsonNode.Parse(handler.Body!)!["text"]!.GetValue<string>().Should().Be("Hello");
        result.BytesWritten.Should().Be(audio.Length);
        destination.Written.Should().Equal(audio);
        // Decoding is incremental: no single Advance carries the whole
        // payload, and span hints stay bounded by the staging buffer.
        destination.AdvanceCounts.Should().HaveCountGreaterThan(10);
        destination.AdvanceCounts.Max().Should().BeLessThanOrEqualTo(6_144);
        destination.SizeHints.Max().Should().BeLessThanOrEqualTo(6_144);
        result.Usage!.ProcessedCharactersCount.Should().Be(5);
        result.Usage.ModelId.Should().Be("inworld-tts-2");
        result.TimestampInfo!.WordAlignment!.Words.Should().Equal("Hello");
    }

    [TestMethod]
    public async Task Sink_HandlesBytewiseEscapedAndUnpaddedBase64()
    {
        // 0xFB 0xFF 0xFE is "+//+"; the slashes arrive JSON-escaped.
        // 0x01 0x02 is "AQI=" and arrives unpadded in the second call.
        using var handler = new FakeHandler(
            """{"audioContent":"+\/\/+","usage":null}""",
            chunkSize: 1);
        using var http = new HttpClient(handler);
        using var client = new InworldClient("portal-key", httpClient: http);
        var destination = new ArrayBufferWriter<byte>();

        var result = await client.TextToSpeech.SynthesizeSpeechToAsync(
            "Hello", "Sarah", InworldTtsModels.RealtimeTts2, destination);

        result.BytesWritten.Should().Be(3);
        destination.WrittenSpan.ToArray().Should().Equal(0xFB, 0xFF, 0xFE);
        result.Usage.Should().BeNull();

        using var handler2 = new FakeHandler("""{"audioContent":"AQI"}""", chunkSize: 1);
        using var http2 = new HttpClient(handler2);
        using var client2 = new InworldClient("portal-key", httpClient: http2);
        var destination2 = new ArrayBufferWriter<byte>();

        var result2 = await client2.TextToSpeech.SynthesizeSpeechToAsync(Request(), destination2);

        result2.BytesWritten.Should().Be(2);
        destination2.WrittenSpan.ToArray().Should().Equal(1, 2);
    }

    [TestMethod]
    public async Task Sink_MissingOrNullAudioContentWritesNothing()
    {
        foreach (var payload in new[]
                 {
                     """{"usage":{"processedCharactersCount":5}}""",
                     """{"audioContent":null,"usage":{"processedCharactersCount":5}}""",
                     """{"audioContent":"","usage":{"processedCharactersCount":5}}""",
                 })
        {
            using var handler = new FakeHandler(payload, chunkSize: 3);
            using var http = new HttpClient(handler);
            using var client = new InworldClient("portal-key", httpClient: http);
            var destination = new ArrayBufferWriter<byte>();

            var result = await client.TextToSpeech.SynthesizeSpeechToAsync(Request(), destination);

            result.BytesWritten.Should().Be(0);
            destination.WrittenCount.Should().Be(0);
            result.Usage!.ProcessedCharactersCount.Should().Be(5);
        }
    }

    [TestMethod]
    public async Task Sink_ErrorStatusThrowsApiExceptionAndWritesNothing()
    {
        using var handler = new FakeHandler(
            """{"code":16,"message":"invalid api key"}""",
            chunkSize: 1024,
            status: HttpStatusCode.Unauthorized);
        using var http = new HttpClient(handler);
        using var client = new InworldClient("portal-key", httpClient: http);
        var destination = new ArrayBufferWriter<byte>();

        Func<Task> call = () => client.TextToSpeech.SynthesizeSpeechToAsync(Request(), destination);

        var exception = (await call.Should().ThrowAsync<ApiException>()).Which;
        exception.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        exception.ResponseBody.Should().Contain("invalid api key");
        destination.WrittenCount.Should().Be(0);
    }

    [TestMethod]
    public async Task Sink_RetriesRetryableStatusBeforeWritingAudio()
    {
        using var handler = new FakeHandler(
            """{"audioContent":"AQID"}""",
            chunkSize: 1024,
            statusSequence: [HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK]);
        using var http = new HttpClient(handler);
        using var client = new InworldClient("portal-key", httpClient: http);
        var destination = new ArrayBufferWriter<byte>();

        var result = await client.TextToSpeech.SynthesizeSpeechToAsync(
            Request(),
            destination,
            new AutoSDKRequestOptions
            {
                Retry = new AutoSDKRetryOptions { MaxAttempts = 3, Delay = TimeSpan.Zero },
            });

        handler.Attempts.Should().Be(2);
        result.BytesWritten.Should().Be(3);
        destination.WrittenSpan.ToArray().Should().Equal(1, 2, 3);
    }

    [TestMethod]
    public async Task Sink_MalformedResponsesThrowApiException()
    {
        foreach (var payload in new[]
                 {
                     """{"audioContent":"AQID*"}""",
                     """{"audioContent":"QQ==QQ=="}""",
                     """{"audioContent":"AQID","audioContent":"BAUG"}""",
                     """{"audioContent":"AQID"} trailing""",
                     "{\"audioContent\":\"AQID",
                     """not json""",
                 })
        {
            using var handler = new FakeHandler(payload, chunkSize: 2);
            using var http = new HttpClient(handler);
            using var client = new InworldClient("portal-key", httpClient: http);
            var destination = new ArrayBufferWriter<byte>();

            Func<Task> call = () => client.TextToSpeech.SynthesizeSpeechToAsync(Request(), destination);

            await call.Should().ThrowAsync<ApiException>($"payload {payload} is malformed");
        }
    }

    private sealed class RecordingBufferWriter : IBufferWriter<byte>
    {
        private readonly List<byte> _written = [];
        private byte[] _current = [];

        public List<int> AdvanceCounts { get; } = [];

        public List<int> SizeHints { get; } = [];

        public byte[] Written => [.. _written];

        public void Advance(int count)
        {
            AdvanceCounts.Add(count);
            _written.AddRange(_current.AsSpan(0, count).ToArray());
        }

        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            SizeHints.Add(sizeHint);
            _current = new byte[Math.Max(sizeHint, 1)];
            return _current;
        }

        public Span<byte> GetSpan(int sizeHint = 0)
        {
            SizeHints.Add(sizeHint);
            _current = new byte[Math.Max(sizeHint, 1)];
            return _current;
        }
    }

    private sealed class FakeHandler(
        string payload,
        int chunkSize,
        HttpStatusCode status = HttpStatusCode.OK,
        HttpStatusCode[]? statusSequence = null) : HttpMessageHandler
    {
        public Uri? Uri { get; private set; }

        public string? Authorization { get; private set; }

        public string? Body { get; private set; }

        public int Attempts { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Attempts++;
            Uri = request.RequestUri;
            Authorization = request.Headers.Authorization?.ToString();
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            var effectiveStatus = statusSequence is { } sequence
                ? sequence[Math.Min(Attempts - 1, sequence.Length - 1)]
                : status;
            return new HttpResponseMessage(effectiveStatus)
            {
                Content = new StreamContent(
                    new ChunkedStream(Encoding.UTF8.GetBytes(payload), chunkSize)),
            };
        }
    }

    private sealed class ChunkedStream(byte[] bytes, int chunkSize) : MemoryStream(bytes)
    {
        public override int Read(byte[] buffer, int offset, int count) =>
            base.Read(buffer, offset, Math.Min(chunkSize, count));

        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(chunkSize, buffer.Length)], cancellationToken);
    }
}
