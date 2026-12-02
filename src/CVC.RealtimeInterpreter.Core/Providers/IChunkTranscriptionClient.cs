namespace CVC.RealtimeInterpreter.Core.Providers;

/// <summary>File-request STT over a bounded in-memory PCM phrase; implementations never save recordings.</summary>
public interface IChunkTranscriptionClient
{
    Task CheckConnectionAsync(CancellationToken cancellationToken);
    Task<string> TranscribeAsync(ReadOnlyMemory<byte> pcm24KhzMono16, CancellationToken cancellationToken);
}
