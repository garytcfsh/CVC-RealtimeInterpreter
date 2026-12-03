using System.Threading.Channels;
using CVC.RealtimeInterpreter.Core.Providers;

namespace CVC.RealtimeInterpreter.Desktop.Diagnostics;

/// <summary>In-memory services for actual ViewModel/view diagnostics. No network or credentials.</summary>
internal sealed class PreviewLiveServices : ILiveAiServiceFactory, ITranslationService
{
    public Connection Transcription { get; } = new();
    public LiveAiFailure? PreparationFailure
    {
        get; set;
    }
    public LiveAiFailure? TranslationFailure
    {
        get; set;
    }
    public Func<TranscriptionUpdate, CancellationToken, Task<TranslationResult>>? TranslationHandler
    {
        get; set;
    }

    public Task<PreparedLiveAiServices> PrepareAsync(ProviderConfiguration configuration, CancellationToken cancellationToken)
    {
        if (PreparationFailure is LiveAiFailure failure)
        {
            throw new LiveAiException(failure, ProviderCapability.Stt);
        }

        return Task.FromResult(new PreparedLiveAiServices(() => Transcription, this));
    }

    public Task<TranslationResult> TranslateAsync(TranscriptionUpdate source, CancellationToken cancellationToken = default)
    {
        if (TranslationHandler is not null)
        {
            return TranslationHandler(source, cancellationToken);
        }

        if (TranslationFailure is LiveAiFailure failure)
        {
            throw new LiveAiException(failure, ProviderCapability.Translation);
        }

        string text = source.Text.Contains("欢迎", StringComparison.Ordinal) || source.Text.Contains("歡迎", StringComparison.Ordinal)
            ? "Welcome to today's Sunday worship service."
            : "Today we reflect on how to support one another";
        return Task.FromResult(new TranslationResult(source.SegmentId, source.Revision, text, null));
    }

    internal sealed class Connection : ILiveTranscriptionConnection
    {
        private readonly Channel<TranscriptionUpdate> updates = Channel.CreateUnbounded<TranscriptionUpdate>();
        public Task ConnectAsync(CancellationToken token) => Task.CompletedTask;
        public Task AppendAsync(ReadOnlyMemory<byte> data, CancellationToken token) => Task.CompletedTask;
        public void Emit(TranscriptionUpdate update) => updates.Writer.TryWrite(update);
        public void Fail() => updates.Writer.TryComplete(new LiveAiException(LiveAiFailure.Network, ProviderCapability.Stt));
        public Task CompleteInputAsync(CancellationToken token)
        {
            updates.Writer.TryComplete();
            return Task.CompletedTask;
        }

        public IAsyncEnumerable<TranscriptionUpdate> ReadUpdatesAsync(CancellationToken token) => updates.Reader.ReadAllAsync(token);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
