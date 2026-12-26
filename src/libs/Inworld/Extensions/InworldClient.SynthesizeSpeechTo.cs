#nullable enable

using System.Buffers;
using System.Buffers.Text;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace Inworld;

/// <summary>
/// Metadata returned by the sink-based REST synthesis overloads. The audio
/// itself is written to the caller's <see cref="IBufferWriter{T}"/> and is
/// never materialized as a <see cref="byte"/> array by the SDK.
/// </summary>
/// <param name="BytesWritten">Number of decoded audio bytes written to the destination.</param>
/// <param name="Usage">Token/character usage metadata, when returned by the API.</param>
/// <param name="TimestampInfo">Timestamp information, when returned by the API.</param>
public readonly record struct SynthesizeSpeechToResult(
    long BytesWritten,
    Usage? Usage,
    TimestampInfo? TimestampInfo);

public partial class TextToSpeechClient
{
    /// <summary>
    /// Synthesize speech from text using the specified voice and model,
    /// decoding the base64 <c>audioContent</c> of the REST response directly
    /// into <paramref name="destination"/> as the response streams in.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Unlike <see cref="SynthesizeSpeechAsync(SynthesizeSpeechRequest, AutoSDKRequestOptions?, CancellationToken)"/>,
    /// this overload never allocates a payload-sized <see cref="byte"/> array
    /// or base64 string: the JSON body is scanned incrementally over a fixed
    /// rented buffer and each complete base64 quantum is decoded with
    /// <c>Base64.DecodeFromUtf8</c>
    /// straight into spans obtained from <paramref name="destination"/>.
    /// The caller owns the destination memory (for example a rented lease
    /// exposed as an <see cref="IBufferWriter{T}"/>); the SDK only calls
    /// <see cref="IBufferWriter{T}.GetSpan(int)"/> and
    /// <see cref="IBufferWriter{T}.Advance(int)"/> on it. Only the small
    /// <c>usage</c>/<c>timestampInfo</c> objects are materialized.
    /// </para>
    /// <para>
    /// Retries configured through <see cref="Options"/> apply only before any
    /// audio has been written (transport failures and retryable status
    /// codes). Once writing starts the destination cannot be rewound, so a
    /// failure mid-body surfaces immediately and the destination may contain
    /// a partial audio prefix that the caller must discard.
    /// </para>
    /// <para>
    /// If the response contains no <c>audioContent</c> (or it is null/empty),
    /// the result reports <see cref="SynthesizeSpeechToResult.BytesWritten"/>
    /// as 0, mirroring a null <see cref="SynthesizeSpeechResponse.AudioContent"/>
    /// on the array-based overload.
    /// </para>
    /// </remarks>
    /// <param name="request">The synthesis request.</param>
    /// <param name="destination">Destination for the decoded audio bytes.</param>
    /// <param name="requestOptions">Per-request overrides such as headers, query parameters, timeout, and retries.</param>
    /// <param name="cancellationToken">The token to cancel the operation with.</param>
    /// <exception cref="ApiException">The API returned an error status, or a success body could not be parsed.</exception>
    public async Task<SynthesizeSpeechToResult> SynthesizeSpeechToAsync(
        SynthesizeSpeechRequest request,
        IBufferWriter<byte> destination,
        AutoSDKRequestOptions? requestOptions = default,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(destination);

        PrepareArguments(client: HttpClient);
        PrepareSynthesizeSpeechArguments(httpClient: HttpClient, request: request);

        var authorizations = EndPointSecurityResolver.ResolveAuthorizations(
            availableAuthorizations: Authorizations,
            securityRequirements: s_SynthesizeSpeechSecurityRequirements,
            operationName: "SynthesizeSpeechToAsync");

        using var timeoutCancellationTokenSource = AutoSDKRequestOptionsSupport.CreateTimeoutCancellationTokenSource(
            clientOptions: Options,
            requestOptions: requestOptions,
            cancellationToken: cancellationToken);
        var effectiveCancellationToken = timeoutCancellationTokenSource?.Token ?? cancellationToken;
        var maxAttempts = AutoSDKRequestOptionsSupport.GetMaxAttempts(
            clientOptions: Options,
            requestOptions: requestOptions,
            supportsRetry: true);

        HttpRequestMessage CreateHttpRequest()
        {
            var pathBuilder = new PathBuilder(
                path: "/tts/v1/voice",
                baseUri: HttpClient.BaseAddress);
            var path = AutoSDKRequestOptionsSupport.AppendQueryParameters(
                path: pathBuilder.ToString(),
                clientParameters: Options.QueryParameters,
                requestParameters: requestOptions?.QueryParameters);
            var httpRequest = new HttpRequestMessage(
                method: HttpMethod.Post,
                requestUri: new Uri(path, UriKind.RelativeOrAbsolute));
#if NET6_0_OR_GREATER
            httpRequest.Version = HttpVersion.Version11;
            httpRequest.VersionPolicy = HttpVersionPolicy.RequestVersionOrHigher;
#endif

            foreach (var authorization in authorizations)
            {
                if (authorization.Type == "Http" ||
                    authorization.Type == "OAuth2" ||
                    authorization.Type == "OpenIdConnect")
                {
                    httpRequest.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
                        scheme: authorization.Name,
                        parameter: authorization.Value);
                }
                else if (authorization.Type == "ApiKey" &&
                         authorization.Location == "Header")
                {
                    httpRequest.Headers.Add(authorization.Name, authorization.Value);
                }
            }

            httpRequest.Content = new StringContent(
                content: request.ToJson(JsonSerializerContext),
                encoding: Encoding.UTF8,
                mediaType: "application/json");
            AutoSDKRequestOptionsSupport.ApplyHeaders(
                request: httpRequest,
                clientHeaders: Options.Headers,
                requestHeaders: requestOptions?.Headers);

            PrepareRequest(client: HttpClient, request: httpRequest);
            PrepareSynthesizeSpeechRequest(
                httpClient: HttpClient,
                httpRequestMessage: httpRequest,
                request: request);

            return httpRequest;
        }

        AutoSDKHookContext HookContext(
            HttpRequestMessage httpRequest,
            HttpResponseMessage? response,
            Exception? exception,
            int attempt,
            bool willRetry,
            TimeSpan? retryDelay,
            string retryReason) =>
            AutoSDKRequestOptionsSupport.CreateHookContext(
                operationId: "SynthesizeSpeech",
                methodName: "SynthesizeSpeechToAsync",
                pathTemplate: "/tts/v1/voice",
                httpMethod: "POST",
                baseUri: BaseUri,
                request: httpRequest,
                response: response,
                exception: exception,
                clientOptions: Options,
                requestOptions: requestOptions,
                attempt: attempt,
                maxAttempts: maxAttempts,
                willRetry: willRetry,
                retryDelay: retryDelay,
                retryReason: retryReason,
                cancellationToken: effectiveCancellationToken);

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            using var httpRequest = CreateHttpRequest();
            await AutoSDKRequestOptionsSupport.OnBeforeRequestAsync(
                clientOptions: Options,
                context: HookContext(httpRequest, null, null, attempt, false, null, string.Empty))
                .ConfigureAwait(false);

            HttpResponseMessage response;
            try
            {
                response = await HttpClient.SendAsync(
                    request: httpRequest,
                    completionOption: HttpCompletionOption.ResponseHeadersRead,
                    cancellationToken: effectiveCancellationToken).ConfigureAwait(false);
            }
            catch (HttpRequestException exception)
            {
                // Nothing has been written to the destination yet, so a retry
                // cannot duplicate audio.
                var willRetry = attempt < maxAttempts && !effectiveCancellationToken.IsCancellationRequested;
                var retryDelay = willRetry
                    ? AutoSDKRequestOptionsSupport.GetRetryDelay(
                        clientOptions: Options,
                        requestOptions: requestOptions,
                        response: null,
                        attempt: attempt)
                    : (TimeSpan?)null;
                await AutoSDKRequestOptionsSupport.OnAfterErrorAsync(
                    clientOptions: Options,
                    context: HookContext(httpRequest, null, exception, attempt, willRetry, retryDelay, "exception"))
                    .ConfigureAwait(false);
                if (!willRetry)
                {
                    throw;
                }

                await AutoSDKRequestOptionsSupport.DelayBeforeRetryAsync(
                    retryDelay: retryDelay ?? TimeSpan.Zero,
                    cancellationToken: effectiveCancellationToken).ConfigureAwait(false);
                continue;
            }

            using (response)
            {
                if (attempt < maxAttempts &&
                    AutoSDKRequestOptionsSupport.ShouldRetryStatusCode(response.StatusCode))
                {
                    var retryDelay = AutoSDKRequestOptionsSupport.GetRetryDelay(
                        clientOptions: Options,
                        requestOptions: requestOptions,
                        response: response,
                        attempt: attempt);
                    await AutoSDKRequestOptionsSupport.OnAfterErrorAsync(
                        clientOptions: Options,
                        context: HookContext(
                            httpRequest,
                            response,
                            null,
                            attempt,
                            willRetry: true,
                            retryDelay,
                            "status:" + ((int)response.StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture)))
                        .ConfigureAwait(false);
                    await AutoSDKRequestOptionsSupport.DelayBeforeRetryAsync(
                        retryDelay: retryDelay,
                        cancellationToken: effectiveCancellationToken).ConfigureAwait(false);
                    continue;
                }

                ProcessResponse(client: HttpClient, response: response);
                ProcessSynthesizeSpeechResponse(
                    httpClient: HttpClient,
                    httpResponseMessage: response);

                if (response.IsSuccessStatusCode)
                {
                    await AutoSDKRequestOptionsSupport.OnAfterSuccessAsync(
                        clientOptions: Options,
                        context: HookContext(httpRequest, response, null, attempt, false, null, string.Empty))
                        .ConfigureAwait(false);

                    return await ReadSynthesizeSpeechToAsync(
                        response,
                        destination,
                        effectiveCancellationToken).ConfigureAwait(false);
                }

                await AutoSDKRequestOptionsSupport.OnAfterErrorAsync(
                    clientOptions: Options,
                    context: HookContext(httpRequest, response, null, attempt, false, null, string.Empty))
                    .ConfigureAwait(false);

                throw await CreateErrorExceptionAsync(response, effectiveCancellationToken)
                    .ConfigureAwait(false);
            }
        }

        throw new InvalidOperationException("No response received.");
    }

    /// <summary>
    /// Synthesize speech from text using the specified voice and model,
    /// decoding the base64 <c>audioContent</c> of the REST response directly
    /// into <paramref name="destination"/> as the response streams in.
    /// See <see cref="SynthesizeSpeechToAsync(SynthesizeSpeechRequest, IBufferWriter{byte}, AutoSDKRequestOptions?, CancellationToken)"/>
    /// for the allocation and retry contract.
    /// </summary>
    /// <param name="text">The text to synthesize. Maximum 2,000 characters.</param>
    /// <param name="voiceId">Voice identifier.</param>
    /// <param name="modelId">Model identifier. Use `inworld-tts-2` for flagship quality and steering, or `inworld-tts-2-flash` for the lowest latency and cost.</param>
    /// <param name="destination">Destination for the decoded audio bytes.</param>
    /// <param name="audioConfig">Audio output configuration for TTS synthesis.</param>
    /// <param name="temperature">Sampling temperature in the range (0, 2]. Defaults to 1.0.</param>
    /// <param name="timestampType">Timestamp granularity returned alongside TTS audio.</param>
    /// <param name="applyTextNormalization">Whether text normalization is applied before synthesis.</param>
    /// <param name="deliveryMode">Variation and expressiveness mode for Realtime TTS-2.</param>
    /// <param name="language">BCP-47 language tag (for example `en-US`, `fr-FR`, or `ja-JP`). Omit to auto-detect the input language.</param>
    /// <param name="instruction">English speaking-style direction for the whole request. Supported by `inworld-tts-2`; inline bracketed instructions can override it.</param>
    /// <param name="enhanceGeneration">Apply denoising to reduce background noise and synthesis artifacts.</param>
    /// <param name="synthesisContext">Prior synthesis requests used to improve continuity for short or ambiguous text. Context text is not billed.</param>
    /// <param name="requestOptions">Per-request overrides such as headers, query parameters, timeout, and retries.</param>
    /// <param name="cancellationToken">The token to cancel the operation with.</param>
    /// <exception cref="ApiException">The API returned an error status, or a success body could not be parsed.</exception>
    public Task<SynthesizeSpeechToResult> SynthesizeSpeechToAsync(
        string text,
        string voiceId,
        string modelId,
        IBufferWriter<byte> destination,
        AudioConfig? audioConfig = default,
        double? temperature = default,
        TimestampType? timestampType = default,
        ApplyTextNormalization? applyTextNormalization = default,
        DeliveryMode? deliveryMode = default,
        string? language = default,
        string? instruction = default,
        bool? enhanceGeneration = default,
        SynthesisContext? synthesisContext = default,
        AutoSDKRequestOptions? requestOptions = default,
        CancellationToken cancellationToken = default) =>
        SynthesizeSpeechToAsync(
            new SynthesizeSpeechRequest
            {
                Text = text,
                VoiceId = voiceId,
                ModelId = modelId,
                AudioConfig = audioConfig,
                Temperature = temperature,
                TimestampType = timestampType,
                ApplyTextNormalization = applyTextNormalization,
                DeliveryMode = deliveryMode,
                Language = language,
                Instruction = instruction,
                EnhanceGeneration = enhanceGeneration,
                SynthesisContext = synthesisContext,
            },
            destination,
            requestOptions,
            cancellationToken);

    private async Task<SynthesizeSpeechToResult> ReadSynthesizeSpeechToAsync(
        HttpResponseMessage response,
        IBufferWriter<byte> destination,
        CancellationToken cancellationToken)
    {
        using var parser = new SynthesizeSpeechSinkParser(destination);
        var buffer = ArrayPool<byte>.Shared.Rent(16 * 1024);
        Usage? usage;
        TimestampInfo? timestampInfo;
        try
        {
            using var stream = await response.Content
                .ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            while (true)
            {
                var read = await stream.ReadAsync(
                    buffer.AsMemory(),
                    cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                parser.Feed(buffer.AsSpan(0, read));
            }

            parser.Finish();
            usage = parser.UsageJson is { } usageJson
                ? Usage.FromJson(usageJson, JsonSerializerContext)
                : null;
            timestampInfo = parser.TimestampInfoJson is { } timestampInfoJson
                ? TimestampInfo.FromJson(timestampInfoJson, JsonSerializerContext)
                : null;
        }
        catch (JsonException exception)
        {
            throw ApiException.Create(
                statusCode: response.StatusCode,
                message: exception.Message,
                innerException: exception,
                responseBody: null,
                responseHeaders: response.Headers.ToDictionary(
                    h => h.Key,
                    h => h.Value));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return new SynthesizeSpeechToResult(parser.BytesWritten, usage, timestampInfo);
    }

    private async Task<ApiException> CreateErrorExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        string? content = null;
        Exception? exception = null;
        RpcStatus? value = null;
        try
        {
            content = await response.Content
                .ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            value = content is not { Length: > 0 } ? null : RpcStatus.FromJson(content, JsonSerializerContext);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            exception = ex;
        }

        return ApiException<RpcStatus>.Create(
            statusCode: response.StatusCode,
            message: content is { Length: > 0 } ? content : response.ReasonPhrase ?? string.Empty,
            innerException: exception,
            responseBody: content,
            responseObject: value,
            responseHeaders: response.Headers.ToDictionary(
                h => h.Key,
                h => h.Value));
    }

    /// <summary>
    /// Incremental scanner for the <c>SynthesizeSpeechResponse</c> JSON body.
    /// <see cref="Utf8JsonReader"/> cannot report a partially buffered string
    /// token, so feeding it chunk-wise would force buffering the whole
    /// base64 <c>audioContent</c> value before decoding could start. This
    /// scanner instead walks the top-level object byte by byte over fixed
    /// rented buffers, decodes complete base64 quanta straight into the
    /// destination, captures the small <c>usage</c>/<c>timestampInfo</c>
    /// values verbatim for the generated deserializers, and skips unknown
    /// properties generically.
    /// </summary>
    private sealed class SynthesizeSpeechSinkParser : IDisposable
    {
        private const int Base64StagingSize = 8 * 1024;

        private enum State
        {
            BeforeObject,
            PropertyNameOrEnd,
            InPropertyName,
            AfterPropertyName,
            BeforeValue,
            InAudioContent,
            CaptureValue,
            SkipValue,
            AfterValue,
            Done,
        }

        private enum Property
        {
            Unknown,
            AudioContent,
            Usage,
            TimestampInfo,
        }

        private readonly IBufferWriter<byte> _destination;
        private readonly byte[] _base64Staging = ArrayPool<byte>.Shared.Rent(Base64StagingSize);
        private readonly byte[] _propertyName = new byte[64];
        private State _state = State.BeforeObject;
        private Property _property = Property.Unknown;
        private int _propertyNameLength;
        private bool _propertyNameOverflow;
        private bool _inStringEscape;
        private int _unicodeEscapeRemaining;
        private int _unicodeEscapeValue;
        private bool _seenAudioContent;
        private int _base64Length;
        private int _base64Padding;
        private int _valueDepth;
        private bool _valueInString;
        private bool _valueStarted;
        private PooledCapture? _capture;
        private string? _usageJson;
        private string? _timestampInfoJson;

        public SynthesizeSpeechSinkParser(IBufferWriter<byte> destination)
        {
            _destination = destination;
        }

        public long BytesWritten { get; private set; }

        public string? UsageJson => _usageJson;

        public string? TimestampInfoJson => _timestampInfoJson;

        public void Dispose()
        {
            ArrayPool<byte>.Shared.Return(_base64Staging);
            _capture?.Dispose();
            _capture = null;
        }

        public void Feed(ReadOnlySpan<byte> chunk)
        {
            var index = 0;
            while (index < chunk.Length)
            {
                switch (_state)
                {
                    case State.InAudioContent:
                        index = FeedAudioContent(chunk, index);
                        break;
                    case State.CaptureValue:
                    case State.SkipValue:
                        index = FeedGenericValue(chunk, index);
                        break;
                    default:
                        FeedByte(chunk[index]);
                        index++;
                        break;
                }
            }
        }

        public void Finish()
        {
            if (_state != State.Done)
            {
                throw new JsonException(
                    "The synthesize speech response ended before the JSON object was complete.");
            }
        }

        private void FeedByte(byte b)
        {
            switch (_state)
            {
                case State.BeforeObject:
                    if (IsWhitespace(b))
                    {
                        return;
                    }

                    if (b != (byte)'{')
                    {
                        throw Unexpected(b, "the start of the response object");
                    }

                    _state = State.PropertyNameOrEnd;
                    return;

                case State.PropertyNameOrEnd:
                    if (IsWhitespace(b) || b == (byte)',')
                    {
                        return;
                    }

                    if (b == (byte)'}')
                    {
                        _state = State.Done;
                        return;
                    }

                    if (b != (byte)'"')
                    {
                        throw Unexpected(b, "a property name");
                    }

                    _propertyNameLength = 0;
                    _propertyNameOverflow = false;
                    _inStringEscape = false;
                    _unicodeEscapeRemaining = 0;
                    _state = State.InPropertyName;
                    return;

                case State.InPropertyName:
                    FeedPropertyNameByte(b);
                    return;

                case State.AfterPropertyName:
                    if (IsWhitespace(b))
                    {
                        return;
                    }

                    if (b != (byte)':')
                    {
                        throw Unexpected(b, "':' after a property name");
                    }

                    _state = State.BeforeValue;
                    return;

                case State.BeforeValue:
                    if (IsWhitespace(b))
                    {
                        return;
                    }

                    BeginValue(b);
                    return;

                case State.AfterValue:
                    if (IsWhitespace(b))
                    {
                        return;
                    }

                    if (b == (byte)',')
                    {
                        _state = State.PropertyNameOrEnd;
                        return;
                    }

                    if (b == (byte)'}')
                    {
                        _state = State.Done;
                        return;
                    }

                    throw Unexpected(b, "',' or '}' after a property value");

                case State.Done:
                    if (IsWhitespace(b))
                    {
                        return;
                    }

                    throw Unexpected(b, "the end of the response");

                default:
                    throw new JsonException("The synthesize speech response parser reached an invalid state.");
            }
        }

        private void FeedPropertyNameByte(byte b)
        {
            if (_unicodeEscapeRemaining > 0)
            {
                _unicodeEscapeValue = (_unicodeEscapeValue << 4) | HexValue(b);
                if (--_unicodeEscapeRemaining == 0)
                {
                    AppendPropertyNameByte(
                        _unicodeEscapeValue < 0x80 ? (byte)_unicodeEscapeValue : (byte)'?');
                }

                return;
            }

            if (_inStringEscape)
            {
                _inStringEscape = false;
                if (b == (byte)'u')
                {
                    _unicodeEscapeRemaining = 4;
                    _unicodeEscapeValue = 0;
                    return;
                }

                AppendPropertyNameByte(Unescape(b));
                return;
            }

            switch (b)
            {
                case (byte)'\\':
                    _inStringEscape = true;
                    return;
                case (byte)'"':
                    _property = _propertyNameOverflow
                        ? Property.Unknown
                        : _propertyName.AsSpan(0, _propertyNameLength) switch
                        {
                            var name when name.SequenceEqual("audioContent"u8) => Property.AudioContent,
                            var name when name.SequenceEqual("usage"u8) => Property.Usage,
                            var name when name.SequenceEqual("timestampInfo"u8) => Property.TimestampInfo,
                            _ => Property.Unknown,
                        };
                    _state = State.AfterPropertyName;
                    return;
                default:
                    if (b < 0x20)
                    {
                        throw new JsonException("Unescaped control character in a property name.");
                    }

                    AppendPropertyNameByte(b);
                    return;
            }
        }

        private void AppendPropertyNameByte(byte b)
        {
            if (_propertyNameLength < _propertyName.Length)
            {
                _propertyName[_propertyNameLength++] = b;
            }
            else
            {
                _propertyNameOverflow = true;
            }
        }

        private void BeginValue(byte b)
        {
            switch (_property)
            {
                case Property.AudioContent:
                    if (_seenAudioContent)
                    {
                        throw new JsonException(
                            "The synthesize speech response contains more than one 'audioContent' value; " +
                            "the destination cannot be rewound to apply last-value-wins semantics.");
                    }

                    _seenAudioContent = true;
                    if (b == (byte)'"')
                    {
                        _inStringEscape = false;
                        _unicodeEscapeRemaining = 0;
                        _state = State.InAudioContent;
                        return;
                    }

                    if (b == (byte)'n')
                    {
                        BeginGenericValue(b, capture: false);
                        return;
                    }

                    throw Unexpected(b, "a base64 string for 'audioContent'");

                case Property.Usage:
                case Property.TimestampInfo:
                    BeginGenericValue(b, capture: true);
                    return;

                default:
                    BeginGenericValue(b, capture: false);
                    return;
            }
        }

        private void BeginGenericValue(byte b, bool capture)
        {
            _valueDepth = 0;
            _valueInString = false;
            _valueStarted = false;
            _inStringEscape = false;
            if (capture)
            {
                _capture ??= new PooledCapture();
                _capture.Reset();
                _state = State.CaptureValue;
            }
            else
            {
                _state = State.SkipValue;
            }

            FeedGenericValueByte(b);
        }

        private int FeedGenericValue(ReadOnlySpan<byte> chunk, int index)
        {
            while (index < chunk.Length && _state is State.CaptureValue or State.SkipValue)
            {
                if (!FeedGenericValueByte(chunk[index]))
                {
                    // The byte is the delimiter that ended a literal value;
                    // it still has to be interpreted by the AfterValue state.
                    FeedByte(chunk[index]);
                }

                index++;
            }

            return index;
        }

        /// <returns><see langword="true"/> when the byte was consumed as part of the value.</returns>
        private bool FeedGenericValueByte(byte b)
        {
            var capture = _state == State.CaptureValue;

            if (_valueInString)
            {
                CaptureByte(capture, b);
                if (_inStringEscape)
                {
                    _inStringEscape = false;
                }
                else if (b == (byte)'\\')
                {
                    _inStringEscape = true;
                }
                else if (b == (byte)'"')
                {
                    _valueInString = false;
                    if (_valueDepth == 0)
                    {
                        EndGenericValue();
                    }
                }

                return true;
            }

            switch (b)
            {
                case (byte)'"':
                    _valueStarted = true;
                    _valueInString = true;
                    CaptureByte(capture, b);
                    return true;
                case (byte)'{' or (byte)'[':
                    _valueStarted = true;
                    _valueDepth++;
                    CaptureByte(capture, b);
                    return true;
                case (byte)'}' or (byte)']':
                    if (_valueDepth == 0)
                    {
                        // Closes the top-level object, ending a literal value.
                        EndGenericValue();
                        return false;
                    }

                    _valueDepth--;
                    CaptureByte(capture, b);
                    if (_valueDepth == 0)
                    {
                        EndGenericValue();
                    }

                    return true;
                case (byte)',' when _valueDepth == 0:
                    EndGenericValue();
                    return false;
                default:
                    if (IsWhitespace(b) && _valueDepth == 0 && _valueStarted)
                    {
                        EndGenericValue();
                        return false;
                    }

                    if (b < 0x20 && !IsWhitespace(b))
                    {
                        throw new JsonException("Unescaped control character in the response JSON.");
                    }

                    _valueStarted = true;
                    CaptureByte(capture, b);
                    return true;
            }
        }

        private void CaptureByte(bool capture, byte b)
        {
            if (capture)
            {
                _capture!.Append(b);
            }
        }

        private void EndGenericValue()
        {
            if (_state == State.CaptureValue)
            {
                var json = _capture!.ToJsonString();
                if (_property == Property.Usage)
                {
                    _usageJson = json == "null" ? null : json;
                }
                else if (_property == Property.TimestampInfo)
                {
                    _timestampInfoJson = json == "null" ? null : json;
                }
            }

            _state = State.AfterValue;
        }

        private int FeedAudioContent(ReadOnlySpan<byte> chunk, int index)
        {
            while (index < chunk.Length && _state == State.InAudioContent)
            {
                if (_unicodeEscapeRemaining > 0)
                {
                    _unicodeEscapeValue = (_unicodeEscapeValue << 4) | HexValue(chunk[index]);
                    index++;
                    if (--_unicodeEscapeRemaining == 0)
                    {
                        if (_unicodeEscapeValue >= 0x80)
                        {
                            throw new JsonException("Non-ASCII character in the base64 'audioContent' value.");
                        }

                        AppendBase64Byte((byte)_unicodeEscapeValue);
                    }

                    continue;
                }

                if (_inStringEscape)
                {
                    _inStringEscape = false;
                    var escaped = chunk[index++];
                    if (escaped == (byte)'u')
                    {
                        _unicodeEscapeRemaining = 4;
                        _unicodeEscapeValue = 0;
                    }
                    else
                    {
                        AppendBase64Byte(Unescape(escaped));
                    }

                    continue;
                }

                var b = chunk[index];
                if (b == (byte)'"')
                {
                    index++;
                    FlushBase64(final: true);
                    _state = State.AfterValue;
                    break;
                }

                if (b == (byte)'\\')
                {
                    _inStringEscape = true;
                    index++;
                    continue;
                }

                // Fast path: stage the longest run of plain base64 characters
                // in this chunk without per-byte state checks. Whitespace is
                // tolerated (and dropped), matching byte[] JSON converters.
                var runStart = index;
                while (index < chunk.Length && IsBase64Byte(chunk[index]))
                {
                    index++;
                }

                if (index > runStart)
                {
                    AppendBase64(chunk[runStart..index]);
                    continue;
                }

                if (IsWhitespace(b))
                {
                    index++;
                    continue;
                }

                throw new JsonException(
                    $"Invalid character 0x{b:X2} in the base64 'audioContent' value.");
            }

            return index;
        }

        private void AppendBase64(ReadOnlySpan<byte> bytes)
        {
            ValidateBase64Padding(bytes);
            while (!bytes.IsEmpty)
            {
                var space = Base64StagingSize - _base64Length;
                var take = Math.Min(space, bytes.Length);
                bytes[..take].CopyTo(_base64Staging.AsSpan(_base64Length));
                _base64Length += take;
                bytes = bytes[take..];
                if (_base64Length == Base64StagingSize)
                {
                    FlushBase64(final: false);
                }
            }
        }

        private void AppendBase64Byte(byte b)
        {
            if (IsWhitespace(b))
            {
                return;
            }

            if (!IsBase64Byte(b))
            {
                throw new JsonException(
                    $"Invalid character 0x{b:X2} in the base64 'audioContent' value.");
            }

            ValidateBase64Padding(stackalloc byte[] { b });
            _base64Staging[_base64Length++] = b;
            if (_base64Length == Base64StagingSize)
            {
                FlushBase64(final: false);
            }
        }

        private void ValidateBase64Padding(ReadOnlySpan<byte> bytes)
        {
            // '=' padding may only appear as the last one or two characters
            // of the whole value; without this check, chunked decoding could
            // accept padding in the middle of the value at a staging
            // boundary.
            var paddingIndex = bytes.IndexOf((byte)'=');
            if (_base64Padding > 0)
            {
                if (paddingIndex != 0 || bytes.ContainsAnyExcept((byte)'='))
                {
                    throw new JsonException("Base64 padding in the middle of the 'audioContent' value.");
                }

                _base64Padding += bytes.Length;
            }
            else if (paddingIndex >= 0)
            {
                if (bytes[paddingIndex..].ContainsAnyExcept((byte)'='))
                {
                    throw new JsonException("Base64 padding in the middle of the 'audioContent' value.");
                }

                _base64Padding = bytes.Length - paddingIndex;
            }

            if (_base64Padding > 2)
            {
                throw new JsonException("Too much base64 padding in the 'audioContent' value.");
            }
        }

        private void FlushBase64(bool final)
        {
            var length = final ? _base64Length : _base64Length & ~3;
            if (length == 0)
            {
                return;
            }

            var source = _base64Staging.AsSpan(0, length);
            var remainder = _base64Length - length;

            if (final && length % 4 != 0)
            {
                // Tolerate unpadded base64 (some protobuf JSON encoders omit
                // padding): complete the last quantum in the staging buffer.
                if (length % 4 == 1)
                {
                    throw new JsonException("The base64 'audioContent' value has an invalid length.");
                }

                var paddedLength = length + (4 - length % 4);
                _base64Staging.AsSpan(length, paddedLength - length).Fill((byte)'=');
                source = _base64Staging.AsSpan(0, paddedLength);
            }

            var maxDecoded = source.Length / 4 * 3;
            var destinationSpan = _destination.GetSpan(maxDecoded);
            if (destinationSpan.Length < maxDecoded)
            {
                throw new InvalidOperationException(
                    "The destination IBufferWriter<byte> returned a span smaller than the requested size hint.");
            }
            var status = Base64.DecodeFromUtf8(
                source,
                destinationSpan,
                out var consumed,
                out var written);
            if (status != OperationStatus.Done || consumed != source.Length)
            {
                throw new JsonException(
                    "The 'audioContent' value is not valid base64.");
            }

            _destination.Advance(written);
            BytesWritten += written;

            if (remainder > 0)
            {
                _base64Staging.AsSpan(length, remainder).CopyTo(_base64Staging);
            }

            _base64Length = remainder;
        }

        private static bool IsWhitespace(byte b) =>
            b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n';

        private static bool IsBase64Byte(byte b) =>
            b is >= (byte)'A' and <= (byte)'Z' or
                >= (byte)'a' and <= (byte)'z' or
                >= (byte)'0' and <= (byte)'9' or
                (byte)'+' or (byte)'/' or (byte)'=';

        private static byte Unescape(byte b) => b switch
        {
            (byte)'"' => (byte)'"',
            (byte)'\\' => (byte)'\\',
            (byte)'/' => (byte)'/',
            (byte)'b' => (byte)'\b',
            (byte)'f' => (byte)'\f',
            (byte)'n' => (byte)'\n',
            (byte)'r' => (byte)'\r',
            (byte)'t' => (byte)'\t',
            _ => throw new JsonException($"Invalid JSON escape '\\{(char)b}'."),
        };

        private static int HexValue(byte b) => b switch
        {
            >= (byte)'0' and <= (byte)'9' => b - (byte)'0',
            >= (byte)'a' and <= (byte)'f' => b - (byte)'a' + 10,
            >= (byte)'A' and <= (byte)'F' => b - (byte)'A' + 10,
            _ => throw new JsonException("Invalid hex digit in a JSON unicode escape."),
        };

        private static JsonException Unexpected(byte b, string expected) =>
            new($"Expected {expected} in the synthesize speech response but found 0x{b:X2}.");
    }

    /// <summary>
    /// Growable capture buffer over <see cref="ArrayPool{T}"/> for the small
    /// non-audio JSON values. The captured text is materialized as a string
    /// only so the generated <c>FromJson</c> deserializers can consume it.
    /// </summary>
    private sealed class PooledCapture : IDisposable
    {
        private byte[] _buffer = ArrayPool<byte>.Shared.Rent(256);
        private int _length;

        public void Reset() => _length = 0;

        public void Append(byte b)
        {
            if (_length == _buffer.Length)
            {
                var next = ArrayPool<byte>.Shared.Rent(_buffer.Length * 2);
                _buffer.AsSpan(0, _length).CopyTo(next);
                ArrayPool<byte>.Shared.Return(_buffer);
                _buffer = next;
            }

            _buffer[_length++] = b;
        }

        public string ToJsonString() => Encoding.UTF8.GetString(_buffer, 0, _length);

        public void Dispose() => ArrayPool<byte>.Shared.Return(_buffer);
    }
}
