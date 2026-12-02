using CVC.RealtimeInterpreter.Core.Providers.Groq;
using CVC.RealtimeInterpreter.Core.Providers.OpenAi;

namespace CVC.RealtimeInterpreter.Core.Providers;

public sealed class LiveAiServiceFactory(IProviderCredentialStore credentials, HttpClient http,
    Func<IRealtimeTransport>? transports = null) : ILiveAiServiceFactory
{
    public async Task<PreparedLiveAiServices> PrepareAsync(ProviderConfiguration configuration, CancellationToken cancellationToken)
    {
        var stt = Resolve(configuration, ProviderCapability.Stt);
        // A service with no selected model is simply not enabled.
        ResolvedService? translation = configuration.Translation.Active is null
            ? null : Resolve(configuration, ProviderCapability.Translation);
        bool supportedStt = stt.Entry.ConnectionType == ProviderConnectionType.Groq ||
            stt.Entry.ConnectionType == ProviderConnectionType.OpenAi && stt.Model.Id == "gpt-live-transcribe";
        if (!supportedStt || translation?.Entry.ConnectionType == ProviderConnectionType.AzureSpeech)
        {
            throw new LiveAiException(LiveAiFailure.UnsupportedProvider,
                !supportedStt ? ProviderCapability.Stt : ProviderCapability.Translation);
        }

        string sttKey = await ReadKeyAsync(stt.Entry.Id, ProviderCapability.Stt, cancellationToken).ConfigureAwait(false);
        string? translationKey = translation is null ? null
            : await ReadKeyAsync(translation.Entry.Id, ProviderCapability.Translation, cancellationToken).ConfigureAwait(false);
        Uri sttBase = new(stt.Entry.Endpoint.TrimEnd('/') + "/");
        UriBuilder websocket = new(new Uri(sttBase, "realtime"))
        {
            Scheme = sttBase.Scheme == "https" ? "wss" : "ws",
            Port = sttBase.IsDefaultPort ? -1 : sttBase.Port,
            Query = "intent=transcription"
        };
        ITranslationService? translationService = null;
        if (translation is not null)
        {
            Uri translationEndpoint = new(new Uri(translation.Entry.Endpoint.TrimEnd('/') + "/"), "chat/completions");
            translationService = new OpenAiTranslationService(http, translationEndpoint, translationKey!,
                translation.Model.Id, translation.Prompt);
        }

        Func<ILiveTranscriptionConnection> createTranscription = stt.Entry.ConnectionType == ProviderConnectionType.Groq
            ? () => new ChunkedTranscriptionConnection(new GroqTranscriptionClient(http, sttBase, sttKey, stt.Model.Id, stt.Prompt))
            : () => new OpenAiRealtimeTranscription(websocket.Uri, sttKey, stt.Model.Id,
                transports?.Invoke() ?? new RealtimeWebSocketTransport(), stt.Prompt);
        return new(createTranscription, translationService);
    }

    private static ResolvedService Resolve(ProviderConfiguration configuration, ProviderCapability role)
    {
        try
        {
            return configuration.Resolve(role);
        }
        catch (InvalidDataException)
        {
            throw new LiveAiException(LiveAiFailure.MissingSelection, role);
        }
    }

    private async Task<string> ReadKeyAsync(Guid id, ProviderCapability role, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            string? key = await credentials.ReadKeyAsync(id).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new LiveAiException(LiveAiFailure.MissingKey, role);
            }

            key = key.Trim();
            return key.Any(char.IsWhiteSpace) || key.Any(char.IsControl)
                ? throw new LiveAiException(LiveAiFailure.Authentication, role) : key;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new LiveAiException(LiveAiFailure.MissingKey, role);
        }
    }
}
