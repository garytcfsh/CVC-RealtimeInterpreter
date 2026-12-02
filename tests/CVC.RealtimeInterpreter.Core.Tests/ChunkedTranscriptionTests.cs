using System.Buffers.Binary;
using System.Collections.Concurrent;
using CVC.RealtimeInterpreter.Core.Providers;
using Xunit;

namespace CVC.RealtimeInterpreter.Core.Tests;

public sealed class ChunkedTranscriptionTests
{
    [Fact]
    public async Task Growing_preview_and_final_replace_the_same_phrase_without_overlapping_the_next_phrase()
    {
        FakeClient client = new();
        await using ChunkedTranscriptionConnection connection = new(client);
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(3));
        await connection.ConnectAsync(timeout.Token);
        await using var reader = connection.ReadUpdatesAsync(timeout.Token).GetAsyncEnumerator();
        await connection.AppendAsync(Pcm(2), timeout.Token);
        Assert.True(await reader.MoveNextAsync());
        TranscriptionUpdate partial = reader.Current;
        Assert.False(partial.IsFinal);
        Assert.Equal(1, partial.SourceOrder);
        Assert.Null(partial.Confidence);
        Assert.Equal(96000, client.Requests.Single().Length);

        await connection.AppendAsync(Pcm(2), timeout.Token);
        Assert.True(await reader.MoveNextAsync());
        Assert.Equal(partial.SegmentId, reader.Current.SegmentId);
        Assert.True(reader.Current.IsFinal);
        Assert.Equal(2, reader.Current.Revision);
        Assert.Equal(192000, client.Requests.Last().Length);

        await connection.AppendAsync(Pcm(0.5, 2000), timeout.Token);
        await connection.CompleteInputAsync(timeout.Token);
        Assert.True(await reader.MoveNextAsync());
        Assert.True(reader.Current.IsFinal);
        Assert.NotEqual(partial.SegmentId, reader.Current.SegmentId);
        Assert.Equal(2, reader.Current.SourceOrder);
        Assert.Equal(24000, client.Requests.Last().Length);
        Assert.Equal(2000, BinaryPrimitives.ReadInt16LittleEndian(client.Requests.Last()));
        Assert.False(await reader.MoveNextAsync());
    }

    [Fact]
    public async Task A_short_pause_finalizes_speech_and_silence_alone_is_not_uploaded()
    {
        FakeClient client = new();
        await using ChunkedTranscriptionConnection connection = new(client);
        await connection.ConnectAsync(CancellationToken.None);
        await connection.AppendAsync(new byte[48000], CancellationToken.None);
        await connection.AppendAsync(Pcm(0.25), CancellationToken.None);
        await connection.AppendAsync(new byte[24000], CancellationToken.None);
        await connection.CompleteInputAsync(CancellationToken.None);
        List<TranscriptionUpdate> updates = await ReadAllAsync(connection);
        Assert.Single(client.Requests);
        Assert.Single(updates);
        Assert.True(updates[0].IsFinal);
        Assert.Equal(36000, client.Requests.Single().Length);
    }

    [Fact]
    public async Task Silence_only_session_completes_without_transcription_requests()
    {
        FakeClient client = new();
        await using ChunkedTranscriptionConnection connection = new(client);
        await connection.ConnectAsync(CancellationToken.None);
        await connection.AppendAsync(new byte[480000], CancellationToken.None);
        await connection.CompleteInputAsync(CancellationToken.None);
        Assert.Empty(client.Requests);
        Assert.Empty(await ReadAllAsync(connection));
    }

    [Fact]
    public async Task A_superseded_partial_response_is_skipped_when_final_audio_is_already_available()
    {
        FakeClient client = new();
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<string> partial = new(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Handler = (audio, token) =>
        {
            if (audio.Length == 96000)
            {
                entered.TrySetResult();
                return partial.Task.WaitAsync(token);
            }

            return Task.FromResult("完整中文。");
        };
        await using ChunkedTranscriptionConnection connection = new(client);
        await connection.ConnectAsync(CancellationToken.None);
        await connection.AppendAsync(Pcm(2), CancellationToken.None);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await connection.AppendAsync(Pcm(2), CancellationToken.None);
        partial.SetResult("過期暫存");
        await connection.CompleteInputAsync(CancellationToken.None);
        TranscriptionUpdate final = Assert.Single(await ReadAllAsync(connection));
        Assert.True(final.IsFinal);
        Assert.Equal("完整中文。", final.Text);
        Assert.Equal(2, final.Revision);
    }

    [Fact]
    public async Task Slow_service_applies_backpressure_and_cancellation_drops_queued_audio()
    {
        FakeClient client = new();
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Handler = async (_, token) =>
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
            return "Too late";
        };
        await using ChunkedTranscriptionConnection connection = new(client);
        using CancellationTokenSource cancellation = new();
        await connection.ConnectAsync(cancellation.Token);
        await connection.AppendAsync(Pcm(2), cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Task append = connection.AppendAsync(Pcm(8), cancellation.Token);
        Assert.False(append.IsCompleted);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => append);
        await connection.DisposeAsync();
        Assert.Single(client.Requests);
        Assert.Empty(await ReadAllAsync(connection));
    }

    [Fact]
    public async Task Provider_rate_limit_is_preserved_by_both_receiver_and_finalizer()
    {
        FakeClient client = new()
        {
            Handler = (_, _) => Task.FromException<string>(new LiveAiException(LiveAiFailure.RateLimited, ProviderCapability.Stt))
        };
        await using ChunkedTranscriptionConnection connection = new(client);
        await connection.ConnectAsync(CancellationToken.None);
        await connection.AppendAsync(Pcm(0.5), CancellationToken.None);
        LiveAiException failure = await Assert.ThrowsAsync<LiveAiException>(() => connection.CompleteInputAsync(CancellationToken.None));
        Assert.Equal(LiveAiFailure.RateLimited, failure.Failure);
        failure = await Assert.ThrowsAsync<LiveAiException>(() => ReadAllAsync(connection));
        Assert.Equal(LiveAiFailure.RateLimited, failure.Failure);
    }

    [Fact]
    public async Task Audio_file_test_uses_the_same_adapter_and_orders_multiple_final_phrases()
    {
        FakeClient client = new();
        PreparedFactory factory = new(client);
        LiveAudioTranscriptionTest tester = new(factory);
        using MemoryStream audio = new(Pcm(12));
        string result = await tester.TranscribeAsync(new(), audio);
        Assert.Equal(3, result.Split(Environment.NewLine).Length);
        Assert.All(client.Requests, pcm => Assert.InRange(pcm.Length, 4800, 196800));
    }

    private static async Task<List<TranscriptionUpdate>> ReadAllAsync(ILiveTranscriptionConnection connection)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(3));
        List<TranscriptionUpdate> result = [];
        await foreach (TranscriptionUpdate update in connection.ReadUpdatesAsync(timeout.Token))
        {
            result.Add(update);
        }

        return result;
    }

    private static byte[] Pcm(double seconds, short sample = 1000)
    {
        byte[] pcm = new byte[(int)(seconds * 48000)];
        for (int offset = 0; offset < pcm.Length; offset += 2)
        {
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(offset), sample);
        }

        return pcm;
    }

    private sealed class FakeClient : IChunkTranscriptionClient
    {
        public ConcurrentQueue<byte[]> Requests { get; } = new();
        public Func<ReadOnlyMemory<byte>, CancellationToken, Task<string>>? Handler
        {
            get; set;
        }
        public Task CheckConnectionAsync(CancellationToken token) => Task.CompletedTask;
        public Task<string> TranscribeAsync(ReadOnlyMemory<byte> pcm, CancellationToken token)
        {
            Requests.Enqueue(pcm.ToArray());
            return Handler?.Invoke(pcm, token) ?? Task.FromResult("中文 Jesus " + pcm.Length);
        }
    }

    private sealed class PreparedFactory(IChunkTranscriptionClient client) : ILiveAiServiceFactory
    {
        public Task<PreparedLiveAiServices> PrepareAsync(ProviderConfiguration configuration, CancellationToken cancellationToken) =>
            Task.FromResult(new PreparedLiveAiServices(() => new ChunkedTranscriptionConnection(client), null));
    }
}
