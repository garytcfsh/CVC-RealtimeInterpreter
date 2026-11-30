namespace CVC.RealtimeInterpreter.Core.Providers.OpenAi;

public sealed class OpenAiLiveServiceFactory(IProviderCredentialStore credentials, HttpClient http,
    Func<IRealtimeTransport>? transports = null) : ILiveAiServiceFactory
{
    public async Task<PreparedLiveAiServices> PrepareAsync(ProviderConfiguration configuration, CancellationToken cancellationToken)
    {
        var stt = Resolve(configuration, ProviderCapability.Stt);
        var translation = Resolve(configuration, ProviderCapability.Translation);
        if (stt.Profile.ConnectionType != ProviderConnectionType.OpenAi || stt.Model.Id != "gpt-live-transcribe" ||
            translation.Profile.ConnectionType == ProviderConnectionType.AzureSpeech)
        {
            throw new LiveAiException(LiveAiFailure.UnsupportedProvider,
                stt.Profile.ConnectionType != ProviderConnectionType.OpenAi || stt.Model.Id != "gpt-live-transcribe"
                    ? ProviderCapability.Stt : ProviderCapability.Translation);
        }

        string sttKey = await ReadKeyAsync(stt.Profile.Id, ProviderCapability.Stt, cancellationToken).ConfigureAwait(false);
        string translationKey = translation.Profile.Id == stt.Profile.Id ? sttKey :
            await ReadKeyAsync(translation.Profile.Id, ProviderCapability.Translation, cancellationToken).ConfigureAwait(false);
        Uri sttBase = new(stt.Profile.Endpoint.TrimEnd('/') + "/");
        UriBuilder websocket = new(new Uri(sttBase, "realtime"))
        {
            Scheme = sttBase.Scheme == "https" ? "wss" : "ws",
            Port = sttBase.IsDefaultPort ? -1 : sttBase.Port,
            Query = "intent=transcription"
        };
        Uri translationEndpoint = new(new Uri(translation.Profile.Endpoint.TrimEnd('/') + "/"), "chat/completions");
        return new(() => new OpenAiRealtimeTranscription(websocket.Uri, sttKey, stt.Model.Id,
                transports?.Invoke() ?? new RealtimeWebSocketTransport()),
            new OpenAiTranslationService(http, translationEndpoint, translationKey, translation.Model.Id));
    }

    private static (ProviderProfile Profile, ProviderModel Model) Resolve(ProviderConfiguration configuration, ProviderCapability role)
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
