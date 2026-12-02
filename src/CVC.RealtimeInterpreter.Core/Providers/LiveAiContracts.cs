namespace CVC.RealtimeInterpreter.Core.Providers;

public enum LiveAiFailure
{
    MissingSelection,
    MissingKey,
    UnsupportedProvider,
    Authentication,
    QuotaExceeded,
    RateLimited,
    Network,
    InvalidRequest,
    InputUnavailable,
    UnsupportedAudio,
    TranslationUnavailable,
    FinalizationTimeout
}

/// <summary>Safe to present by code. Never contains a credential or provider response body.</summary>
public sealed class LiveAiException(LiveAiFailure failure, ProviderCapability role,
    string? diagnosticCode = null, string? diagnosticParameter = null) : Exception($"{role}: {failure}")
{
    public LiveAiFailure Failure { get; } = failure;
    public ProviderCapability Role { get; } = role;
    public string? DiagnosticCode { get; } = diagnosticCode;
    public string? DiagnosticParameter { get; } = diagnosticParameter;
}

public interface ILiveTranscriptionConnection : IAsyncDisposable
{
    Task ConnectAsync(CancellationToken cancellationToken);
    Task AppendAsync(ReadOnlyMemory<byte> pcm24KhzMono16, CancellationToken cancellationToken);
    Task CompleteInputAsync(CancellationToken cancellationToken);
    IAsyncEnumerable<TranscriptionUpdate> ReadUpdatesAsync(CancellationToken cancellationToken);
}

public sealed record PreparedLiveAiServices(
    Func<ILiveTranscriptionConnection> CreateTranscription,
    ITranslationService? Translation);

public interface ILiveAiServiceFactory
{
    Task<PreparedLiveAiServices> PrepareAsync(ProviderConfiguration configuration, CancellationToken cancellationToken);
}

public interface ITranscriptNormalizer
{
    string Normalize(string text);
}
