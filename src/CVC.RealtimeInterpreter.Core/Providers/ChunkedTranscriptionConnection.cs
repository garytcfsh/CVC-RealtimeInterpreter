using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using CVC.RealtimeInterpreter.Core.Audio;

namespace CVC.RealtimeInterpreter.Core.Providers;

/// <summary>
/// Adapts file-request STT to the live contract. Growing previews replace the same phrase;
/// phrases do not overlap. Only two waiting snapshots are retained, never an unbounded recording.
/// </summary>
public sealed class ChunkedTranscriptionConnection(IChunkTranscriptionClient client) : ILiveTranscriptionConnection
{
    private sealed record Request(Guid Id, long Order, int Revision, byte[] Audio, bool IsFinal);

    private readonly Channel<Request> requests = Channel.CreateBounded<Request>(2);
    private readonly Channel<TranscriptionUpdate> updates = Channel.CreateBounded<TranscriptionUpdate>(64);
    private readonly ConcurrentDictionary<Guid, int> revisions = new();
    private readonly MemoryStream phrase = new();
    private readonly SpeechTurnDetector turns = new();
    private CancellationTokenSource? lifetime;
    private Task? worker;
    private Guid? segmentId;
    private long order;
    private int revision;
    private bool previewQueued;
    private bool completed;
    private Task? disposal;
    private readonly object disposeSync = new();

    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        if (lifetime is not null)
        {
            throw new InvalidOperationException("A transcription connection can be started only once.");
        }

        lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await client.CheckConnectionAsync(lifetime.Token).ConfigureAwait(false);
        worker = ProcessAsync(lifetime.Token);
    }

    public async Task AppendAsync(ReadOnlyMemory<byte> pcm24KhzMono16, CancellationToken cancellationToken)
    {
        if (completed)
        {
            return;
        }

        if (worker is null || pcm24KhzMono16.Length % 2 != 0)
        {
            throw new LiveAiException(LiveAiFailure.UnsupportedAudio, ProviderCapability.Stt);
        }

        // Normalize packet granularity for the detector; file tests may supply larger packets.
        for (int offset = 0; offset < pcm24KhzMono16.Length; offset += 2400)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lifetime!.Token.ThrowIfCancellationRequested();
            if (worker.IsFaulted)
            {
                await worker.ConfigureAwait(false);
            }

            ReadOnlyMemory<byte> frame = pcm24KhzMono16.Slice(offset, Math.Min(2400, pcm24KhzMono16.Length - offset));
            phrase.Write(frame.Span);
            SpeechTurnAction action = turns.Observe(frame.Span);
            if (turns.HasUncommittedSpeech && segmentId is null)
            {
                segmentId = Guid.NewGuid();
                order++;
            }

            if (action == SpeechTurnAction.Commit)
            {
                await QueueFinalAsync(cancellationToken).ConfigureAwait(false);
                ResetPhrase();
            }
            else if (action == SpeechTurnAction.ClearSilence)
            {
                ResetPhrase();
            }
            else if (segmentId is not null && !previewQueued && phrase.Length >= 96000)
            {
                Request preview = Snapshot(false);
                previewQueued = true;
                requests.Writer.TryWrite(preview);
            }
        }
    }

    private Request Snapshot(bool final)
    {
        Guid id = segmentId!.Value;
        revisions[id] = ++revision;
        return new(id, order, revision, phrase.ToArray(), final);
    }

    private async Task QueueFinalAsync(CancellationToken cancellationToken)
    {
        if (segmentId is not null)
        {
            try
            {
                await requests.Writer.WriteAsync(Snapshot(true), cancellationToken).ConfigureAwait(false);
            }
            catch (ChannelClosedException)
            {
                await worker!.ConfigureAwait(false);
                throw new LiveAiException(LiveAiFailure.Network, ProviderCapability.Stt);
            }
        }
    }

    private void ResetPhrase()
    {
        phrase.SetLength(0);
        segmentId = null;
        revision = 0;
        previewQueued = false;
    }

    public async Task CompleteInputAsync(CancellationToken cancellationToken)
    {
        if (worker is null)
        {
            throw new InvalidOperationException("The transcription connection has not started.");
        }

        if (!completed)
        {
            completed = true;
            await QueueFinalAsync(cancellationToken).ConfigureAwait(false);
            ResetPhrase();
            turns.Reset();
            requests.Writer.TryComplete();
        }

        await worker.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task ProcessAsync(CancellationToken token)
    {
        Exception? failure = null;
        try
        {
            await foreach (Request request in requests.Reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                if (!request.IsFinal && revisions.GetValueOrDefault(request.Id) != request.Revision)
                {
                    continue;
                }

                string text = await client.TranscribeAsync(request.Audio, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (!request.IsFinal && revisions.GetValueOrDefault(request.Id) != request.Revision)
                {
                    continue;
                }

                // Empty final text retracts a prior preview instead of inventing content.
                await updates.Writer.WriteAsync(new(request.Id, request.Revision, text, request.IsFinal, null, request.Order), token)
                    .ConfigureAwait(false);
                if (request.IsFinal)
                {
                    revisions.TryRemove(request.Id, out _);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            failure = error is LiveAiException ? error : new LiveAiException(LiveAiFailure.Network, ProviderCapability.Stt);
            throw failure;
        }
        finally
        {
            requests.Writer.TryComplete(failure);
            updates.Writer.TryComplete(failure);
        }
    }

    public async IAsyncEnumerable<TranscriptionUpdate> ReadUpdatesAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (TranscriptionUpdate update in updates.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            yield return update;
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (disposeSync)
        {
            return new(disposal ??= DisposeCoreAsync());
        }
    }

    private async Task DisposeCoreAsync()
    {
        completed = true;
        if (lifetime is not null)
        {
            await lifetime.CancelAsync().ConfigureAwait(false);
        }

        requests.Writer.TryComplete();
        if (worker is not null)
        {
            try
            {
                await worker.ConfigureAwait(false);
            }
            catch (LiveAiException)
            {
                // The receiver/finalizer already presents the typed failure.
            }
        }

        while (requests.Reader.TryRead(out _))
        {
        }

        revisions.Clear();
        phrase.Dispose();
        updates.Writer.TryComplete();
        lifetime?.Dispose();
    }
}
