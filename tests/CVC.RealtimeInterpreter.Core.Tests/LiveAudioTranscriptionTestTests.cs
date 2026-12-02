using System.Threading.Channels;
using CVC.RealtimeInterpreter.Core.Providers;
using CVC.RealtimeInterpreter.Core.Transcripts;
using Xunit;

namespace CVC.RealtimeInterpreter.Core.Tests;

public sealed class LiveAudioTranscriptionTestTests
{
    [Fact]
    public async Task STT_file_test_prepares_only_STT_even_when_other_services_are_selected()
    {
        FakeServices services = new();
        ServiceModel stt = new(Guid.NewGuid(), "Groq", ProviderConnectionType.Groq,
            ProviderCatalog.DefaultEndpoint(ProviderConnectionType.Groq), "whisper-large-v3-turbo");
        ServiceModel translation = new(Guid.NewGuid(), "English", ProviderConnectionType.OpenAi,
            ProviderCatalog.DefaultEndpoint(ProviderConnectionType.OpenAi), "gpt-4.1");
        ProviderConfiguration configuration = new()
        {
            Stt = new()
            {
                Models = [stt],
                ActiveId = stt.Id
            },
            Translation = new()
            {
                Models = [translation],
                ActiveId = translation.Id
            }
        };
        await new LiveAudioTranscriptionTest(services).TranscribeAsync(configuration, new MemoryStream(new byte[4800]));
        Assert.Same(configuration.Stt, services.Prepared!.Stt);
        Assert.Empty(services.Prepared.Translation.Models);
        Assert.Empty(services.Prepared.SpeechGeneration.Models);
        Assert.Equal(translation.Id, configuration.Translation.ActiveId);
    }

    [Fact]
    public async Task Sends_pcm_in_bounded_chunks_and_returns_final_transcription_only()
    {
        FakeServices services = new();
        LiveAudioTranscriptionTest transcriptionTest = new(services);
        byte[] pcm = new byte[20000];

        string transcript = await transcriptionTest.TranscribeAsync(ProviderCatalog.CreateDefaults(),
            new MemoryStream(pcm));

        Assert.Equal("辨識結果。", transcript);
        Assert.Equal(3, services.Connection.Chunks.Count);
        Assert.Equal(9600, services.Connection.Chunks[0].Length);
        Assert.Equal(9600, services.Connection.Chunks[1].Length);
        Assert.Equal(800, services.Connection.Chunks[2].Length);
        Assert.Equal(20000, services.Connection.Chunks.Sum(chunk => chunk.Length));
    }

    private sealed class FakeServices : ILiveAiServiceFactory
    {
        public FakeConnection Connection { get; } = new();
        public ProviderConfiguration? Prepared
        {
            get; private set;
        }

        public Task<PreparedLiveAiServices> PrepareAsync(ProviderConfiguration configuration, CancellationToken cancellationToken)
        {
            Prepared = configuration;
            return Task.FromResult(new PreparedLiveAiServices(() => Connection, new FakeTranslation()));
        }
    }

    private sealed class FakeConnection : ILiveTranscriptionConnection
    {
        private readonly Channel<TranscriptionUpdate> updates = Channel.CreateUnbounded<TranscriptionUpdate>();
        public List<byte[]> Chunks { get; } = [];

        public Task ConnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task AppendAsync(ReadOnlyMemory<byte> pcm24KhzMono16, CancellationToken cancellationToken)
        {
            Chunks.Add(pcm24KhzMono16.ToArray());
            return Task.CompletedTask;
        }

        public Task CompleteInputAsync(CancellationToken cancellationToken)
        {
            updates.Writer.TryWrite(new(Guid.NewGuid(), 1, "辨識結果。", true, null, 1));
            updates.Writer.TryComplete();
            return Task.CompletedTask;
        }

        public IAsyncEnumerable<TranscriptionUpdate> ReadUpdatesAsync(CancellationToken cancellationToken) =>
            updates.Reader.ReadAllAsync(cancellationToken);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeTranslation : ITranslationService
    {
        public Task<TranslationResult> TranslateAsync(TranscriptionUpdate source, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
