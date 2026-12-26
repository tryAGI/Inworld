#nullable enable

namespace Inworld
{
    public partial interface IVoicesClient
    {
        /// <summary>
        /// Clone voice<br/>
        /// Create an Instant Voice Clone (IVC) from one or more short audio<br/>
        /// samples. The returned voice can be used in TTS synthesis.
        /// </summary>
        /// <param name="request"></param>
        /// <param name="requestOptions">Per-request overrides such as headers, query parameters, timeout, retries, and response buffering.</param>
        /// <param name="cancellationToken">The token to cancel the operation with</param>
        /// <exception cref="global::Inworld.ApiException"></exception>
        global::System.Threading.Tasks.Task<global::Inworld.CloneVoiceResponse> CloneVoiceAsync(

            global::Inworld.CloneVoiceRequest request,
            global::Inworld.AutoSDKRequestOptions? requestOptions = default,
            global::System.Threading.CancellationToken cancellationToken = default);
        /// <summary>
        /// Clone voice<br/>
        /// Create an Instant Voice Clone (IVC) from one or more short audio<br/>
        /// samples. The returned voice can be used in TTS synthesis.
        /// </summary>
        /// <param name="request"></param>
        /// <param name="destination">The buffer writer the declared base64 payload is decoded into incrementally, without materializing the response model or a payload array. Array payloads concatenate in document order; a missing or null payload writes nothing. If the call fails after some payload was decoded, the destination may already contain a partial payload.</param>
        /// <returns>The number of payload bytes written to <paramref name="destination"/>.</returns>
        /// <param name="requestOptions">Per-request overrides such as headers, query parameters, timeout, retries, and response buffering.</param>
        /// <param name="cancellationToken">The token to cancel the operation with</param>
        /// <exception cref="global::Inworld.ApiException"></exception>
        global::System.Threading.Tasks.Task<long> CloneVoiceWriteToAsync(

            global::Inworld.CloneVoiceRequest request,
            global::System.Buffers.IBufferWriter<byte> destination,
            global::Inworld.AutoSDKRequestOptions? requestOptions = default,
            global::System.Threading.CancellationToken cancellationToken = default);
        /// <summary>
        /// Clone voice<br/>
        /// Create an Instant Voice Clone (IVC) from one or more short audio<br/>
        /// samples. The returned voice can be used in TTS synthesis.
        /// </summary>
        /// <param name="request"></param>
        /// <param name="requestOptions">Per-request overrides such as headers, query parameters, timeout, retries, and response buffering.</param>
        /// <param name="cancellationToken">The token to cancel the operation with</param>
        /// <exception cref="global::Inworld.ApiException"></exception>
        global::System.Threading.Tasks.Task<global::Inworld.AutoSDKHttpResponse<global::Inworld.CloneVoiceResponse>> CloneVoiceAsResponseAsync(

            global::Inworld.CloneVoiceRequest request,
            global::Inworld.AutoSDKRequestOptions? requestOptions = default,
            global::System.Threading.CancellationToken cancellationToken = default);
        /// <summary>
        /// Clone voice<br/>
        /// Create an Instant Voice Clone (IVC) from one or more short audio<br/>
        /// samples. The returned voice can be used in TTS synthesis.
        /// </summary>
        /// <param name="displayName"></param>
        /// <param name="langCode">
        /// BCP-47-like language code used by Inworld voice APIs.
        /// </param>
        /// <param name="languageCode">
        /// BCP-47 language or locale (for example `en-US`, `en-GB`, or `vi`). Omit to auto-detect from the samples.
        /// </param>
        /// <param name="voiceSamples"></param>
        /// <param name="description"></param>
        /// <param name="tags"></param>
        /// <param name="audioProcessingConfig">
        /// Preprocessing applied to clone-voice samples.
        /// </param>
        /// <param name="requestOptions">Per-request overrides such as headers, query parameters, timeout, retries, and response buffering.</param>
        /// <param name="cancellationToken">The token to cancel the operation with</param>
        /// <exception cref="global::System.InvalidOperationException"></exception>
        global::System.Threading.Tasks.Task<global::Inworld.CloneVoiceResponse> CloneVoiceAsync(
            string displayName,
            global::System.Collections.Generic.IList<global::Inworld.VoiceSample> voiceSamples,
            global::Inworld.LangCode? langCode = default,
            string? languageCode = default,
            string? description = default,
            global::System.Collections.Generic.IList<string>? tags = default,
            global::Inworld.AudioProcessingConfig? audioProcessingConfig = default,
            global::Inworld.AutoSDKRequestOptions? requestOptions = default,
            global::System.Threading.CancellationToken cancellationToken = default);
    }
}