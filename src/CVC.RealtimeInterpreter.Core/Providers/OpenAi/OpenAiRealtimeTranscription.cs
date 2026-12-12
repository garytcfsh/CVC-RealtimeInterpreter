using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using CVC.RealtimeInterpreter.Core.Audio;

namespace CVC.RealtimeInterpreter.Core.Providers.OpenAi;

public sealed class OpenAiRealtimeTranscription(Uri endpoint, string key, string model,
    IRealtimeTransport transport, string? prompt = ProviderCatalog.DefaultTranscriptionPrompt) : ILiveTranscriptionConnection
{
    private readonly Channel<TranscriptionUpdate> updates = Channel.CreateBounded<TranscriptionUpdate>(256);
    // Give the recognizer more audio around Mandarin clause boundaries before a forced commit.
    private readonly SpeechTurnDetector turns = new(maximumSamples: 192000, pauseSamples: 16800,
        preferQuietBoundary: true);
    private readonly Dictionary<string, (Guid Id, StringBuilder Text, int Revision)> items = [];
    private readonly HashSet<string> completedItems = [];
    private readonly Dictionary<string, long> sourceOrder = [];
    private long nextOrder;
    private readonly CancellationTokenSource lifetime = new();
    private readonly TaskCompletionSource configured = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource finalized = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task? receiving;
    private int commits;
    private int completions;
    private int inputCompleted;

    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        await transport.ConnectAsync(endpoint, key, deadline.Token).ConfigureAwait(false);
        receiving = ReceiveLoopAsync();
        Dictionary<string, object> transcription = new()
        {
            ["model"] = model,
            ["languages"] = new[] { "zh-tw", "en" },
            ["delay"] = "low"
        };
        if (!string.IsNullOrWhiteSpace(prompt))
        {
            transcription["prompt"] = prompt;
        }

        await SendAsync(new
        {
            type = "session.update",
            session = new
            {
                type = "transcription",
                audio = new
                {
                    input = new
                    {
                        format = new
                        {
                            type = "audio/pcm",
                            rate = 24000
                        },
                        transcription,
                        turn_detection = (object?)null
                    }
                }
            }
        }, deadline.Token).ConfigureAwait(false);
        await configured.Task.WaitAsync(deadline.Token).ConfigureAwait(false);
    }

    public async Task AppendAsync(ReadOnlyMemory<byte> pcm24KhzMono16, CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref inputCompleted) != 0)
        {
            return;
        }

        await SendAsync(new
        {
            type = "input_audio_buffer.append",
            audio = Convert.ToBase64String(pcm24KhzMono16.Span)
        }, cancellationToken)
            .ConfigureAwait(false);
        switch (turns.Observe(pcm24KhzMono16.Span))
        {
            case SpeechTurnAction.Commit:
                await CommitAsync(cancellationToken).ConfigureAwait(false);
                break;
            case SpeechTurnAction.ClearSilence:
                await SendAsync(new
                {
                    type = "input_audio_buffer.clear"
                }, cancellationToken).ConfigureAwait(false);
                break;
        }
    }

    private Task SendAsync(object value, CancellationToken cancellationToken) =>
        transport.SendAsync(JsonSerializer.Serialize(value), cancellationToken);

    private async Task CommitAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref commits);
        await SendAsync(new
        {
            type = "input_audio_buffer.commit"
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task CompleteInputAsync(CancellationToken cancellationToken)
    {
        if (turns.HasUncommittedSpeech)
        {
            turns.Reset();
            await CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        Volatile.Write(ref inputCompleted, 1);
        if (Volatile.Read(ref completions) >= Volatile.Read(ref commits))
        {
            finalized.TrySetResult();
        }

        await finalized.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        updates.Writer.TryComplete();
    }

    public async IAsyncEnumerable<TranscriptionUpdate> ReadUpdatesAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (TranscriptionUpdate update in updates.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            yield return update;
        }
    }

    private async Task ReceiveLoopAsync()
    {
        try
        {
            while (!lifetime.IsCancellationRequested)
            {
                using JsonDocument document = JsonDocument.Parse(await transport.ReceiveAsync(lifetime.Token).ConfigureAwait(false));
                JsonElement root = document.RootElement;
                string? type = root.GetProperty("type").GetString();
                if (type is "session.updated" or "transcription_session.updated")
                {
                    configured.TrySetResult();
                    continue;
                }

                if (type is "error" or "conversation.item.input_audio_transcription.failed")
                {
                    throw ApiFailureParser.CreateException(root, ProviderCapability.Stt);
                }

                if (type == "input_audio_buffer.committed")
                {
                    sourceOrder.TryAdd(root.GetProperty("item_id").GetString()!, ++nextOrder);
                    continue;
                }

                bool final = type == "conversation.item.input_audio_transcription.completed";
                if (!final && type != "conversation.item.input_audio_transcription.delta")
                {
                    continue;
                }

                string itemId = root.GetProperty("item_id").GetString()!;
                if (completedItems.Contains(itemId))
                {
                    continue;
                }

                if (!items.TryGetValue(itemId, out var item))
                {
                    item = (Guid.NewGuid(), new StringBuilder(), 0);
                }

                if (final)
                {
                    item.Text.Clear().Append(root.GetProperty("transcript").GetString());
                }
                else
                {
                    item.Text.Append(root.GetProperty("delta").GetString());
                }

                if (item.Text.Length > 16000)
                {
                    throw new LiveAiException(LiveAiFailure.InvalidRequest, ProviderCapability.Stt);
                }

                item.Revision++;
                await updates.Writer.WriteAsync(new(item.Id, item.Revision, item.Text.ToString(), final, null,
                    sourceOrder.TryGetValue(itemId, out long order) ? order : null), lifetime.Token)
                    .ConfigureAwait(false);
                if (final)
                {
                    items.Remove(itemId);
                    completedItems.Add(itemId);
                    Interlocked.Increment(ref completions);
                    if (Volatile.Read(ref inputCompleted) != 0 && completions >= commits)
                    {
                        finalized.TrySetResult();
                    }
                }
                else
                {
                    items[itemId] = item;
                }
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            updates.Writer.TryComplete();
        }
        catch (Exception exception)
        {
            Exception safe = exception is LiveAiException ? exception : new LiveAiException(LiveAiFailure.Network, ProviderCapability.Stt);
            configured.TrySetException(safe);
            finalized.TrySetException(safe);
            updates.Writer.TryComplete(safe);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await lifetime.CancelAsync().ConfigureAwait(false);
        await transport.DisposeAsync().ConfigureAwait(false);
        if (receiving is not null)
        {
            await receiving.ConfigureAwait(false);
        }

        lifetime.Dispose();
        if (configured.Task.IsFaulted)
        {
            _ = configured.Task.Exception;
        }

        if (finalized.Task.IsFaulted)
        {
            _ = finalized.Task.Exception;
        }
    }
}
