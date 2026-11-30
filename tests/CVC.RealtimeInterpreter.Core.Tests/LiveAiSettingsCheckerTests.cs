using CVC.RealtimeInterpreter.Core.Providers;
using CVC.RealtimeInterpreter.Core.Transcripts;
using Xunit;

namespace CVC.RealtimeInterpreter.Core.Tests;

public sealed class LiveAiSettingsCheckerTests
{
    [Fact]
    public async Task Checks_transcription_connection_and_translation_service()
    {
        FakeServices services = new();
        LiveAiSettingsChecker checker = new(services);

        await checker.CheckAsync(ProviderCatalog.CreateDefaults());

        Assert.Equal(1, services.PrepareCount);
        Assert.Equal(1, services.Connection.ConnectCount);
        Assert.True(services.Connection.Disposed);
        Assert.Equal("這是一則翻譯連線測試。", services.Translation.Request?.Text);
    }

    private sealed class FakeServices : ILiveAiServiceFactory
    {
        public int PrepareCount
        {
            get; private set;
        }
        public FakeConnection Connection { get; } = new();
        public FakeTranslation Translation { get; } = new();

        public Task<PreparedLiveAiServices> PrepareAsync(ProviderConfiguration configuration, CancellationToken cancellationToken)
        {
            PrepareCount++;
            return Task.FromResult(new PreparedLiveAiServices(() => Connection, Translation));
        }
    }

    private sealed class FakeConnection : ILiveTranscriptionConnection
    {
        public int ConnectCount
        {
            get; private set;
        }
        public bool Disposed
        {
            get; private set;
        }

        public Task ConnectAsync(CancellationToken cancellationToken)
        {
            ConnectCount++;
            return Task.CompletedTask;
        }

        public Task AppendAsync(ReadOnlyMemory<byte> pcm24KhzMono16, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task CompleteInputAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public IAsyncEnumerable<TranscriptionUpdate> ReadUpdatesAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeTranslation : ITranslationService
    {
        public TranscriptionUpdate? Request
        {
            get; private set;
        }

        public Task<TranslationResult> TranslateAsync(TranscriptionUpdate source, CancellationToken cancellationToken = default)
        {
            Request = source;
            return Task.FromResult(new TranslationResult(source.SegmentId, source.Revision, "Connection test passed.", null));
        }
    }
}
