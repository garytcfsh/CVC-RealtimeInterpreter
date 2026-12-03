namespace CVC.RealtimeInterpreter.Core.Transcripts;

public enum SpeechOutputState
{
    NotRequested,
    Queued,
    Generating,
    Playing,
    Played,
    Failed
}

public enum SpeechOutputFailure
{
    None,
    NotConfigured,
    MissingKey,
    UnsupportedProvider,
    Authentication,
    QuotaExceeded,
    RateLimited,
    InvalidRequest,
    Network,
    Playback
}

/// <summary>Provider-independent sentence pair. Confidence markers are set only from available evidence.</summary>
public sealed record TranscriptSegment(
    Guid Id,
    long Sequence,
    int Revision,
    string Mandarin,
    string English,
    bool IsFinal,
    bool IsCurrent = false,
    bool MandarinLowConfidence = false,
    bool EnglishLowConfidence = false,
    SpeechOutputState SpeechOutputState = SpeechOutputState.NotRequested,
    SpeechOutputFailure SpeechOutputFailure = SpeechOutputFailure.None,
    string SpeechStatusLabel = "",
    bool CanRetrySpeech = false,
    SpeechTextProgress? SpeechProgress = null,
    bool IsTranslationFinal = false);
