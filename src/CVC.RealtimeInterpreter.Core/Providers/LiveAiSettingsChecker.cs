namespace CVC.RealtimeInterpreter.Core.Providers;

public sealed class LiveAiSettingsChecker(ILiveAiServiceFactory services)
{
    public async Task CheckAsync(ProviderConfiguration configuration, CancellationToken cancellationToken = default)
    {
        PreparedLiveAiServices prepared = await services.PrepareAsync(configuration, cancellationToken).ConfigureAwait(false);
        await using (ILiveTranscriptionConnection transcription = prepared.CreateTranscription())
        {
            await transcription.ConnectAsync(cancellationToken).ConfigureAwait(false);
        }

        if (prepared.Translation is not null)
        {
            await prepared.Translation.TranslateAsync(
                new TranscriptionUpdate(Guid.NewGuid(), 1, "這是一則翻譯連線測試。", true, null), cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
