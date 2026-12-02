namespace CVC.RealtimeInterpreter.Core.Providers;

public sealed class LiveAudioTranscriptionTest(ILiveAiServiceFactory services)
{
    private const int ChunkSize = 9600;
    private const long MaximumPcmBytes = 5_760_000;
    private const int MaximumTranscriptCharacters = 32000;

    public async Task<string> TranscribeAsync(ProviderConfiguration configuration, Stream pcmAudio,
        CancellationToken cancellationToken = default)
    {
        // A speech-only diagnostic must not require credentials/configuration for other services.
        ProviderConfiguration sttOnly = new()
        {
            Stt = configuration.Stt
        };
        PreparedLiveAiServices prepared = await services.PrepareAsync(sttOnly, cancellationToken)
            .ConfigureAwait(false);
        await using ILiveTranscriptionConnection connection = prepared.CreateTranscription();
        await connection.ConnectAsync(cancellationToken).ConfigureAwait(false);

        Task<List<TranscriptionUpdate>> receive = ReadUpdatesAsync(connection, cancellationToken);
        byte[] buffer = new byte[ChunkSize];
        long totalBytes = 0;
        int read;
        while ((read = await pcmAudio.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            totalBytes += read;
            if (totalBytes > MaximumPcmBytes)
            {
                throw new InvalidDataException("Decoded audio exceeds the two-minute STT test limit.");
            }

            if (read % 2 != 0)
            {
                throw new InvalidDataException("Decoded audio is not aligned to 16-bit PCM samples.");
            }

            await connection.AppendAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        await connection.CompleteInputAsync(cancellationToken).ConfigureAwait(false);
        List<TranscriptionUpdate> updates = await receive.ConfigureAwait(false);
        TranscriptionUpdate[] completed = updates.Where(update => update.IsFinal)
            .OrderBy(update => update.SourceOrder ?? long.MaxValue)
            .ToArray();
        string transcript = string.Join(Environment.NewLine, completed.Select(update => update.Text.Trim())
            .Where(text => text.Length > 0));
        if (transcript.Length > MaximumTranscriptCharacters)
        {
            throw new InvalidDataException("The transcription exceeded the display limit.");
        }

        return transcript;
    }

    private static async Task<List<TranscriptionUpdate>> ReadUpdatesAsync(
        ILiveTranscriptionConnection connection, CancellationToken cancellationToken)
    {
        List<TranscriptionUpdate> updates = [];
        await foreach (TranscriptionUpdate update in connection.ReadUpdatesAsync(cancellationToken).ConfigureAwait(false))
        {
            updates.Add(update);
        }

        return updates;
    }
}
