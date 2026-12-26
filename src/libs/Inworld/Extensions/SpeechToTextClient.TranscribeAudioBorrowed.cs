using System.Text.Json;

namespace Inworld;

public sealed partial class SpeechToTextClient
{
    /// <summary>
    /// Transcribe a complete audio file taken as borrowed memory: the
    /// audio is streamed into the JSON request body as base64 chunk by chunk,
    /// without the SDK copying it into a <see cref="byte"/> array or
    /// materializing the whole body or its base64 text as a string.
    /// </summary>
    /// <remarks>
    /// The generated overload takes the audio as a
    /// <see cref="byte"/> array inside <paramref name="request"/> and
    /// serializes the whole request with <c>ToJson</c> into a
    /// <see cref="StringContent"/>, so a 1 MiB recording pays a byte-array
    /// copy, a ~1.4 MB base64 string, the whole body string and its UTF-8
    /// copy. This overload serializes <paramref name="request"/> as a small
    /// skeleton and splices the borrowed audio in as streamed base64;
    /// <paramref name="request"/> must therefore carry an empty
    /// <c>AudioData.Content</c> placeholder (<c>Content = []</c>), and a
    /// non-empty content is rejected because there would be no placeholder
    /// to splice into.
    /// The audio memory is borrowed: the SDK only reads it while a request
    /// attempt is being sent, never retains or copies it, so it must stay alive
    /// and unmodified until the returned task completes, including any
    /// retries, where each attempt builds a fresh request and content over the
    /// same memory. Authorization, headers, query parameters, timeout, hooks
    /// and retry policy match the generated overload, which is unchanged.
    /// </remarks>
    /// <param name="request">The transcription request with an empty <c>AudioData.Content</c> placeholder.</param>
    /// <param name="audio">The borrowed audio bytes.</param>
    /// <param name="requestOptions">Per-request overrides such as headers, query parameters, timeout and retries.</param>
    /// <param name="cancellationToken">The token to cancel the operation with.</param>
    /// <exception cref="ApiException">The server returned a non-success status code.</exception>
    public async Task<TranscribeResponse> TranscribeAudioAsync(
        TranscribeRequest request,
        ReadOnlyMemory<byte> audio,
        AutoSDKRequestOptions? requestOptions = default,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.AudioData);

        PrepareArguments(client: HttpClient);
        PrepareTranscribeAudioArguments(
            httpClient: HttpClient,
            request: request);
        var authorizations = EndPointSecurityResolver.ResolveAuthorizations(
            availableAuthorizations: Authorizations,
            securityRequirements: s_TranscribeAudioSecurityRequirements,
            operationName: nameof(TranscribeAudioAsync));

        using var timeoutCancellationTokenSource =
            AutoSDKRequestOptionsSupport.CreateTimeoutCancellationTokenSource(
                clientOptions: Options,
                requestOptions: requestOptions,
                cancellationToken: cancellationToken);
        var effectiveCancellationToken =
            timeoutCancellationTokenSource?.Token ?? cancellationToken;
        var maxAttempts = AutoSDKRequestOptionsSupport.GetMaxAttempts(
            clientOptions: Options,
            requestOptions: requestOptions,
            supportsRetry: true);

        // Serialized once; every attempt reuses the skeleton bytes and
        // re-reads the borrowed audio through a fresh content. The
        // skeleton must carry an empty audioData.content placeholder.
        var skeleton = JsonSerializer.SerializeToUtf8Bytes(
            request, typeof(TranscribeRequest), JsonSerializerContext);

        HttpRequestMessage CreateHttpRequest()
        {
            var pathBuilder = new PathBuilder(
                path: "/stt/v1/transcribe",
                baseUri: HttpClient.BaseAddress);

            var path = AutoSDKRequestOptionsSupport.AppendQueryParameters(
                path: pathBuilder.ToString(),
                clientParameters: Options.QueryParameters,
                requestParameters: requestOptions?.QueryParameters);

            var httpRequest = new HttpRequestMessage(
                method: HttpMethod.Post,
                requestUri: new Uri(path, UriKind.RelativeOrAbsolute));
#if NET6_0_OR_GREATER
            httpRequest.Version = System.Net.HttpVersion.Version11;
            httpRequest.VersionPolicy = HttpVersionPolicy.RequestVersionOrHigher;
#endif
            foreach (var authorization in authorizations)
            {
                if (authorization.Type == "Http" ||
                    authorization.Type == "OAuth2" ||
                    authorization.Type == "OpenIdConnect")
                {
                    httpRequest.Headers.Authorization =
                        new System.Net.Http.Headers.AuthenticationHeaderValue(
                            scheme: authorization.Name,
                            parameter: authorization.Value);
                }
                else if (authorization.Type == "ApiKey" &&
                         authorization.Location == "Header")
                {
                    httpRequest.Headers.Add(authorization.Name, authorization.Value);
                }
            }

            httpRequest.Content = CreateContent();
            AutoSDKRequestOptionsSupport.ApplyHeaders(
                request: httpRequest,
                clientHeaders: Options.Headers,
                requestHeaders: requestOptions?.Headers);

            PrepareRequest(client: HttpClient, request: httpRequest);
            PrepareTranscribeAudioRequest(
                httpClient: HttpClient,
                httpRequestMessage: httpRequest,
                request: request);
            return httpRequest;
        }

        HttpContent CreateContent()
        {
            return new BorrowedBase64JsonContent(
                skeleton: skeleton,
                placeholder: "\"content\":\"\"",
                inputs: [audio],
                prefixes: ["\"content\":\""u8.ToArray()],
                suffix: "\""u8.ToArray());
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
                operationId: "TranscribeAudio",
                methodName: nameof(TranscribeAudioAsync),
                pathTemplate: "/stt/v1/transcribe",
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

        for (var attempt = 1; ; attempt++)
        {
            using var httpRequest = CreateHttpRequest();
            await AutoSDKRequestOptionsSupport.OnBeforeRequestAsync(
                clientOptions: Options,
                context: HookContext(
                    httpRequest, null, null, attempt,
                    willRetry: false, retryDelay: null, retryReason: string.Empty))
                .ConfigureAwait(false);

            HttpResponseMessage httpResponse;
            try
            {
                httpResponse = await HttpClient.SendAsync(
                    request: httpRequest,
                    completionOption: HttpCompletionOption.ResponseContentRead,
                    cancellationToken: effectiveCancellationToken).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // The hook must observe every send failure; the original exception is rethrown or retried.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                var willRetry = attempt < maxAttempts &&
                    exception is HttpRequestException &&
                    !effectiveCancellationToken.IsCancellationRequested;
                var retryDelay = willRetry
                    ? AutoSDKRequestOptionsSupport.GetRetryDelay(
                        clientOptions: Options,
                        requestOptions: requestOptions,
                        response: null,
                        attempt: attempt)
                    : (TimeSpan?)null;
                await AutoSDKRequestOptionsSupport.OnAfterErrorAsync(
                    clientOptions: Options,
                    context: HookContext(
                        httpRequest, null, exception, attempt,
                        willRetry, retryDelay, retryReason: "exception"))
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

            using (httpResponse)
            {
                if (attempt < maxAttempts &&
                    AutoSDKRequestOptionsSupport.ShouldRetryStatusCode(httpResponse.StatusCode))
                {
                    var retryDelay = AutoSDKRequestOptionsSupport.GetRetryDelay(
                        clientOptions: Options,
                        requestOptions: requestOptions,
                        response: httpResponse,
                        attempt: attempt);
                    await AutoSDKRequestOptionsSupport.OnAfterErrorAsync(
                        clientOptions: Options,
                        context: HookContext(
                            httpRequest, httpResponse, null, attempt,
                            willRetry: true, retryDelay,
                            retryReason: "status:" + ((int)httpResponse.StatusCode)
                                .ToString(System.Globalization.CultureInfo.InvariantCulture)))
                        .ConfigureAwait(false);
                    await AutoSDKRequestOptionsSupport.DelayBeforeRetryAsync(
                        retryDelay: retryDelay,
                        cancellationToken: effectiveCancellationToken).ConfigureAwait(false);
                    continue;
                }

                ProcessResponse(client: HttpClient, response: httpResponse);
                ProcessTranscribeAudioResponse(
                    httpClient: HttpClient,
                    httpResponseMessage: httpResponse);
                var content = httpResponse.Content is null
                    ? string.Empty
                    : await httpResponse.Content
                        .ReadAsStringAsync(effectiveCancellationToken)
                        .ConfigureAwait(false);
                ProcessResponseContent(
                    client: HttpClient,
                    response: httpResponse,
                    content: ref content);
                ProcessTranscribeAudioResponseContent(
                    httpClient: HttpClient,
                    httpResponseMessage: httpResponse,
                    content: ref content);
                if (!httpResponse.IsSuccessStatusCode)
                {
                    await AutoSDKRequestOptionsSupport.OnAfterErrorAsync(
                        clientOptions: Options,
                        context: HookContext(
                            httpRequest, httpResponse, null, attempt,
                            willRetry: false, retryDelay: null, retryReason: string.Empty))
                        .ConfigureAwait(false);
                    throw ApiException.Create(
                        statusCode: httpResponse.StatusCode,
                        message: content.Length > 0
                            ? content
                            : httpResponse.ReasonPhrase ?? string.Empty,
                        innerException: null,
                        responseBody: content,
                        responseHeaders: httpResponse.Headers.ToDictionary(
                            h => h.Key,
                            h => h.Value));
                }

                await AutoSDKRequestOptionsSupport.OnAfterSuccessAsync(
                    clientOptions: Options,
                    context: HookContext(
                        httpRequest, httpResponse, null, attempt,
                        willRetry: false, retryDelay: null, retryReason: string.Empty))
                    .ConfigureAwait(false);

                return TranscribeResponse.FromJson(content, JsonSerializerContext)
                    ?? throw new InvalidOperationException(
                        $"Response deserialization failed for \"{content}\"");
            }
        }
    }
}
