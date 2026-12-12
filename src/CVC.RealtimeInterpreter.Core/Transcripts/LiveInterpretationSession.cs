using System.Threading.Channels;
using System.Runtime.CompilerServices;
using CVC.RealtimeInterpreter.Core.Audio;
using CVC.RealtimeInterpreter.Core.Providers;

namespace CVC.RealtimeInterpreter.Core.Transcripts;

public enum LiveSessionState
{
    Stopped,
    Connecting,
    Running,
    Reconnecting,
    Finishing,
    Error
}

public sealed record LiveSessionSnapshot(LiveSessionState State, LiveAiFailure? Failure = null,
    ProviderCapability Role = ProviderCapability.Stt, LiveAiFailure? TranslationFailure = null,
    string? FailureCode = null, string? FailureParameter = null,
    string? TranslationFailureCode = null, string? TranslationFailureParameter = null)
{
    public bool IsActive => State is LiveSessionState.Connecting or LiveSessionState.Running or
        LiveSessionState.Reconnecting or LiveSessionState.Finishing;
}

/// <summary>Owns one live run. Transport buffers are bounded; outage audio is never retained.</summary>
public sealed class LiveInterpretationSession : IAsyncDisposable
{
    private readonly AudioInputController audio;
    private readonly ILiveAiServiceFactory services;
    private readonly ITranscriptNormalizer normalizer;
    private readonly TimeSpan finalizationTimeout;
    private readonly TimeSpan reconnectDelay;
    private readonly TimeSpan semanticWait;
    private readonly object sync = new();
    private readonly SemaphoreSlim lifecycle = new(1, 1);
    private readonly Dictionary<Guid, TranscriptSegment> segments = [];
    private readonly Dictionary<Guid, TranscriptionUpdate> pending = [];
    private readonly Dictionary<Guid, int> translatedRevisions = [];
    private readonly Dictionary<Guid, long> partialTimes = [];
    private Channel<Guid>? translationQueue;
    private Channel<byte[]>? acceptingAudio;
    private CancellationTokenSource? lifetime;
    private CancellationTokenSource? attempt;
    private Task? run;
    private Task? translations;
    private long sequence;
    private bool stopping;
    private bool retainHistory;
    private bool translationPaused;
    private bool translationEnabled;
    private LiveAiFailure? captureFailure;
    private string? captureFailureCode;
    private bool disposed;
    private Task? disposal;

    public LiveInterpretationSession(AudioInputController audio, ILiveAiServiceFactory services,
        ITranscriptNormalizer normalizer, TimeSpan? finalizationTimeout = null, TimeSpan? reconnectDelay = null,
        TimeSpan? semanticWait = null)
    {
        this.audio = audio;
        this.services = services;
        this.normalizer = normalizer;
        this.finalizationTimeout = finalizationTimeout ?? TimeSpan.FromSeconds(5);
        this.reconnectDelay = reconnectDelay ?? TimeSpan.FromSeconds(1);
        this.semanticWait = semanticWait ?? TimeSpan.FromSeconds(12);
        audio.DataAvailable += OnAudio;
        audio.Changed += OnAudioChanged;
    }

    public LiveSessionSnapshot Snapshot { get; private set; } = new(LiveSessionState.Stopped);
    public event Action<LiveSessionSnapshot>? Changed;
    public event Action? HistoryReset;
    public event Action<TranscriptSegment>? SegmentChanged;
    public event Action<Guid>? SegmentRemoved;

    public bool TryClearHistory()
    {
        lock (sync)
        {
            if (disposed || Snapshot.IsActive)
            {
                return false;
            }

            ResetHistory();
            return true;
        }
    }

    private void ResetHistory()
    {
        segments.Clear();
        translatedRevisions.Clear();
        sequence = 0;
        HistoryReset?.Invoke();
    }

    public async Task StartAsync(ProviderConfiguration configuration)
    {
        await lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            if (disposed || Snapshot.IsActive)
            {
                return;
            }

            if (run is not null)
            {
                await run.ConfigureAwait(false);
            }

            PreparedLiveAiServices prepared;
            try
            {
                prepared = await services.PrepareAsync(configuration, CancellationToken.None).ConfigureAwait(false);
            }
            catch (LiveAiException error)
            {
                Publish(new(LiveSessionState.Error, error.Failure, error.Role,
                    FailureCode: error.DiagnosticCode, FailureParameter: error.DiagnosticParameter));
                return;
            }

            lock (sync)
            {
                if (!retainHistory)
                {
                    ResetHistory();
                }

                pending.Clear();
                partialTimes.Clear();
                translationPaused = false;
                captureFailure = null;
                stopping = false;
                lifetime?.Dispose();
                lifetime = new();
                translationQueue = Channel.CreateBounded<Guid>(64);
                translationEnabled = prepared.Translation is not null;
                Publish(new(LiveSessionState.Connecting));
                translations = prepared.Translation is null
                    ? null : TranslateAsync(prepared.Translation, translationQueue, lifetime.Token);
                run = RunAsync(prepared, lifetime.Token);
            }
        }
        finally
        {
            lifecycle.Release();
        }
    }

    public void RetryTranslation()
    {
        lock (sync)
        {
            translationPaused = false;
            Publish(Snapshot with
            {
                TranslationFailure = null
            });
        }
    }

    public async Task StopAsync(bool preserveHistory = false)
    {
        await lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            retainHistory = preserveHistory;
            if (!Snapshot.IsActive || lifetime is null || run is null)
            {
                return;
            }

            lock (sync)
            {
                stopping = true;
                Channel<byte[]>? channel = Interlocked.Exchange(ref acceptingAudio, null);
                channel?.Writer.TryComplete();
                if (Snapshot.State is LiveSessionState.Connecting or LiveSessionState.Reconnecting)
                {
                    lifetime.Cancel();
                }

                Publish(Snapshot with
                {
                    State = LiveSessionState.Finishing
                });
            }

            // Stop capture before waiting for provider finalization.
            await audio.StopAsync().ConfigureAwait(false);
            bool timedOut = false;
            try
            {
                await run.WaitAsync(finalizationTimeout).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                timedOut = true;
                await lifetime.CancelAsync().ConfigureAwait(false);
                await run.ConfigureAwait(false);
            }

            lock (sync)
            {
                RemovePartials();
                Publish(Snapshot with
                {
                    State = LiveSessionState.Stopped,
                    Failure = timedOut ? LiveAiFailure.FinalizationTimeout : Snapshot.Failure
                });
            }
        }
        finally
        {
            lifecycle.Release();
        }
    }

    private async Task RunAsync(PreparedLiveAiServices prepared, CancellationToken token)
    {
        int retries = 0;
        try
        {
            while (!token.IsCancellationRequested && !Volatile.Read(ref stopping))
            {
                using CancellationTokenSource current = CancellationTokenSource.CreateLinkedTokenSource(token);
                lock (sync)
                {
                    attempt = current;
                    captureFailure = null;
                    captureFailureCode = null;
                }

                try
                {
                    await using ILiveTranscriptionConnection connection = prepared.CreateTranscription();
                    await connection.ConnectAsync(current.Token).ConfigureAwait(false);
                    current.Token.ThrowIfCancellationRequested();
                    Channel<byte[]> frames = Channel.CreateBounded<byte[]>(12);
                    lock (sync)
                    {
                        if (stopping)
                        {
                            return;
                        }

                        Volatile.Write(ref acceptingAudio, frames);
                    }

                    if (audio.Snapshot.State != AudioInputState.Capturing)
                    {
                        await audio.StartAsync().ConfigureAwait(false);
                    }

                    if (audio.Snapshot.State != AudioInputState.Capturing)
                    {
                        if (Volatile.Read(ref stopping))
                        {
                            return;
                        }

                        throw new LiveAiException(LiveAiFailure.InputUnavailable, ProviderCapability.Stt);
                    }

                    lock (sync)
                    {
                        Publish(Snapshot with
                        {
                            State = LiveSessionState.Running,
                            Failure = null,
                            FailureCode = null,
                            FailureParameter = null
                        });
                    }

                    retries = 0;
                    Task sending = SendAsync(connection, frames, current.Token);
                    Task receiving = ReceiveAsync(connection, current.Token);
                    try
                    {
                        Task first = await Task.WhenAny(sending, receiving).ConfigureAwait(false);
                        await first.ConfigureAwait(false);
                        if (!Volatile.Read(ref stopping))
                        {
                            throw new LiveAiException(LiveAiFailure.Network, ProviderCapability.Stt);
                        }

                        await Task.WhenAll(sending, receiving).ConfigureAwait(false);
                        break;
                    }
                    finally
                    {
                        Volatile.Write(ref acceptingAudio, null);
                        await current.CancelAsync().ConfigureAwait(false);
                        await ObserveAsync(sending, receiving).ConfigureAwait(false);
                    }
                }
                catch (Exception error) when (error is LiveAiException or OperationCanceledException or System.Net.WebSockets.WebSocketException)
                {
                    Volatile.Write(ref acceptingAudio, null);
                    if (token.IsCancellationRequested)
                    {
                        break;
                    }

                    LiveAiFailure failure = captureFailure ?? (error as LiveAiException)?.Failure ?? LiveAiFailure.Network;
                    lock (sync)
                    {
                        RemovePartials();
                        if (stopping)
                        {
                            Publish(Snapshot with
                            {
                                Failure = failure
                            });
                            break;
                        }

                        retainHistory = true;
                        if (failure != LiveAiFailure.Network)
                        {
                            Publish(Snapshot with
                            {
                                State = LiveSessionState.Error,
                                Failure = failure,
                                FailureCode = (error as LiveAiException)?.DiagnosticCode,
                                FailureParameter = (error as LiveAiException)?.DiagnosticParameter
                            });
                            break;
                        }

                        Publish(Snapshot with
                        {
                            State = LiveSessionState.Reconnecting,
                            Failure = failure,
                            FailureCode = captureFailureCode ?? (error as LiveAiException)?.DiagnosticCode
                        });
                    }

                    await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(15000,
                        reconnectDelay.TotalMilliseconds * Math.Pow(2, Math.Min(retries++, 4)))), token).ConfigureAwait(false);
                }
                finally
                {
                    lock (sync)
                    {
                        attempt = null;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            lock (sync)
            {
                retainHistory = true;
                RemovePartials();
                Publish(Snapshot with
                {
                    State = LiveSessionState.Error,
                    Failure = LiveAiFailure.Network
                });
            }
        }
        finally
        {
            Volatile.Write(ref acceptingAudio, null);
            if (Snapshot.State == LiveSessionState.Error && lifetime is not null)
            {
                await lifetime.CancelAsync().ConfigureAwait(false);
            }

            await audio.StopAsync().ConfigureAwait(false);
            translationQueue?.Writer.TryComplete();
            if (translations is not null)
            {
                await ObserveAsync(translations).ConfigureAwait(false);
            }
        }
    }

    private static async Task ObserveAsync(params Task[] tasks)
    {
        try
        {
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The owning operation reports a safe typed failure; observe canceled sibling work.
        }
    }

    private static async Task SendAsync(ILiveTranscriptionConnection connection, Channel<byte[]> frames, CancellationToken token)
    {
        await foreach (byte[] frame in frames.Reader.ReadAllAsync(token).ConfigureAwait(false))
        {
            await connection.AppendAsync(frame, token).ConfigureAwait(false);
        }

        await connection.CompleteInputAsync(token).ConfigureAwait(false);
    }

    private async Task ReceiveAsync(ILiveTranscriptionConnection connection, CancellationToken token)
    {
        long sequenceBase;
        lock (sync)
        {
            sequenceBase = sequence;
        }

        IAsyncEnumerable<TranscriptionUpdate> updates = ReadNormalizedUpdatesAsync(connection, token);
        bool assembleSentences = semanticWait > TimeSpan.Zero;
        if (assembleSentences)
        {
            updates = SemanticTranscriptBuffer.ReadAsync(updates, semanticWait, token);
        }

        await foreach (TranscriptionUpdate update in updates.ConfigureAwait(false))
        {
            if (string.IsNullOrWhiteSpace(update.Text))
            {
                if (update.IsFinal)
                {
                    lock (sync)
                    {
                        if (segments.TryGetValue(update.SegmentId, out TranscriptSegment? empty) && !empty.IsFinal)
                        {
                            segments.Remove(update.SegmentId);
                            pending.Remove(update.SegmentId);
                            SegmentRemoved?.Invoke(update.SegmentId);
                            if (empty.IsCurrent && segments.Values.MaxBy(item => item.Sequence) is { } latest)
                            {
                                SetSegment(latest with
                                {
                                    IsCurrent = true
                                });
                            }
                        }
                    }
                }

                continue;
            }

            string text = update.Text;
            lock (sync)
            {
                segments.TryGetValue(update.SegmentId, out TranscriptSegment? previous);
                if (previous is not null && (previous.IsFinal || previous.Revision >= update.Revision))
                {
                    continue;
                }

                long segmentSequence = previous?.Sequence ?? (update.SourceOrder is long order
                    ? sequenceBase + (assembleSentences ? order * SemanticTranscriptBuffer.OrderStride + update.SourcePart : order)
                    : sequence + 1);
                if (previous is null)
                {
                    sequence = Math.Max(sequence, segmentSequence);
                    foreach (TranscriptSegment old in segments.Values.Where(item => item.IsCurrent && item.Sequence < segmentSequence).ToArray())
                    {
                        SetSegment(old with
                        {
                            IsCurrent = false
                        });
                    }
                }

                SetSegment(new(update.SegmentId, segmentSequence, update.Revision,
                    update.IsFinal ? text : text.TrimEnd('…') + "…", previous?.English ?? (translationEnabled ? "…" : string.Empty), update.IsFinal,
                    previous?.IsCurrent ?? segmentSequence == sequence));
                long now = Environment.TickCount64;
                if (update.IsFinal || !partialTimes.TryGetValue(update.SegmentId, out long last) || now - last >= 700)
                {
                    partialTimes[update.SegmentId] = now;
                    QueueTranslation(update);
                }
                else if (pending.ContainsKey(update.SegmentId))
                {
                    pending[update.SegmentId] = update;
                }
            }
        }
    }

    private async IAsyncEnumerable<TranscriptionUpdate> ReadNormalizedUpdatesAsync(
        ILiveTranscriptionConnection connection, [EnumeratorCancellation] CancellationToken token)
    {
        await foreach (TranscriptionUpdate update in connection.ReadUpdatesAsync(token).ConfigureAwait(false))
        {
            yield return string.IsNullOrWhiteSpace(update.Text)
                ? update
                : update with
                {
                    Text = normalizer.Normalize(update.Text)
                };
        }
    }

    private void QueueTranslation(TranscriptionUpdate update)
    {
        if (!translationEnabled)
        {
            return;
        }

        if (translationPaused)
        {
            MarkUnavailable(update.SegmentId);
            return;
        }

        if (pending.ContainsKey(update.SegmentId))
        {
            pending[update.SegmentId] = update;
        }
        else if (translationQueue!.Writer.TryWrite(update.SegmentId))
        {
            pending[update.SegmentId] = update;
        }
        else
        {
            MarkUnavailable(update.SegmentId);
            Publish(Snapshot with
            {
                TranslationFailure = LiveAiFailure.TranslationUnavailable
            });
        }
    }

    private async Task TranslateAsync(ITranslationService service, Channel<Guid> queue, CancellationToken token)
    {
        try
        {
            await foreach (Guid id in queue.Reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                TranscriptionUpdate source;
                lock (sync)
                {
                    if (!pending.Remove(id, out source!) || translationPaused || !segments.ContainsKey(id))
                    {
                        continue;
                    }

                    long sourceSequence = segments[id].Sequence;
                    source = source with
                    {
                        PreviousContext = segments.Values
                            .Where(item => item.IsFinal && item.Sequence < sourceSequence)
                            .OrderByDescending(item => item.Sequence)
                            .Take(3)
                            .Reverse()
                            .Select(item => item.Mandarin.Length > 400 ? item.Mandarin[..400] : item.Mandarin)
                            .ToArray()
                    };
                }

                try
                {
                    using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                    deadline.CancelAfter(TimeSpan.FromSeconds(10));
                    TranslationResult result = await service.TranslateAsync(source, deadline.Token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    if (result.SegmentId != source.SegmentId || result.Revision != source.Revision || string.IsNullOrWhiteSpace(result.Text))
                    {
                        throw new LiveAiException(LiveAiFailure.InvalidRequest, ProviderCapability.Translation);
                    }
                    lock (sync)
                    {
                        if (!segments.TryGetValue(id, out TranscriptSegment? segment) ||
                            translatedRevisions.GetValueOrDefault(id) >= result.Revision ||
                            (segment.IsFinal && !source.IsFinal))
                        {
                            continue;
                        }

                        translatedRevisions[id] = result.Revision;
                        SetSegment(segment with
                        {
                            English = source.IsFinal ? result.Text : result.Text.TrimEnd('…') + "…",
                            IsTranslationFinal = source.IsFinal
                        });
                        Publish(Snapshot with
                        {
                            TranslationFailure = null,
                            TranslationFailureCode = null,
                            TranslationFailureParameter = null
                        });
                    }
                }
                catch (Exception error)
                {
                    if (token.IsCancellationRequested)
                    {
                        break;
                    }

                    LiveAiFailure failure = (error as LiveAiException)?.Failure ?? LiveAiFailure.Network;
                    lock (sync)
                    {
                        if (segments.TryGetValue(id, out TranscriptSegment? segment) && segment.Revision == source.Revision)
                        {
                            MarkUnavailable(id);
                        }

                        translationPaused = failure is LiveAiFailure.Authentication or LiveAiFailure.QuotaExceeded or
                            LiveAiFailure.InvalidRequest or LiveAiFailure.RateLimited;
                        if (translationPaused)
                        {
                            foreach (Guid queued in pending.Keys.ToArray())
                            {
                                MarkUnavailable(queued);
                            }

                            pending.Clear();
                        }

                        Publish(Snapshot with
                        {
                            TranslationFailure = failure,
                            TranslationFailureCode = (error as LiveAiException)?.DiagnosticCode,
                            TranslationFailureParameter = (error as LiveAiException)?.DiagnosticParameter
                        });
                    }
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        finally
        {
            lock (sync)
            {
                foreach (TranscriptSegment segment in segments.Values.Where(item =>
                    translatedRevisions.GetValueOrDefault(item.Id) < item.Revision).ToArray())
                {
                    MarkUnavailable(segment.Id);
                }
            }
        }
    }

    private void MarkUnavailable(Guid id)
    {
        if (segments.TryGetValue(id, out TranscriptSegment? segment))
        {
            SetSegment(segment with
            {
                English = "[Translation unavailable / 翻譯無法使用]",
                IsTranslationFinal = false
            });
        }
    }

    private void OnAudio(ReadOnlySpan<byte> data, AudioInputFormat format)
    {
        if (data.IsEmpty)
        {
            return;
        }

        Channel<byte[]>? channel = Volatile.Read(ref acceptingAudio);
        if (channel is null)
        {
            return;
        }

        if (format != new AudioInputFormat(24000, 1, 16, AudioSampleEncoding.Pcm) || data.Length % 2 != 0)
        {
            FailCapture(LiveAiFailure.UnsupportedAudio);
        }
        else if (data.Length > 48000 || !channel.Writer.TryWrite(data.ToArray()))
        {
            // Reconnect instead of allowing a slow network to create an audio backlog.
            lock (sync)
            {
                if (!stopping && ReferenceEquals(channel, Volatile.Read(ref acceptingAudio)))
                {
                    FailCapture(LiveAiFailure.Network,
                        data.Length > 48000 ? "audio_packet_too_large" : "audio_upload_queue_full");
                }
            }
        }
    }

    private void OnAudioChanged(AudioInputSnapshot snapshot)
    {
        if (snapshot.State is AudioInputState.Error or AudioInputState.Unavailable)
        {
            FailCapture(LiveAiFailure.InputUnavailable);
        }
    }

    private void FailCapture(LiveAiFailure failure, string? diagnosticCode = null)
    {
        lock (sync)
        {
            captureFailure = failure;
            captureFailureCode = diagnosticCode;
            Volatile.Write(ref acceptingAudio, null);
            attempt?.Cancel();
        }
    }

    private void RemovePartials()
    {
        foreach (TranscriptSegment segment in segments.Values.Where(item => !item.IsFinal).ToArray())
        {
            segments.Remove(segment.Id);
            pending.Remove(segment.Id);
            SegmentRemoved?.Invoke(segment.Id);
        }
    }

    private void SetSegment(TranscriptSegment segment)
    {
        segments[segment.Id] = segment;
        SegmentChanged?.Invoke(segment);
    }

    private void Publish(LiveSessionSnapshot snapshot)
    {
        Snapshot = snapshot;
        Changed?.Invoke(snapshot);
    }

    public ValueTask DisposeAsync()
    {
        lock (sync)
        {
            return new(disposal ??= DisposeCoreAsync());
        }
    }

    private async Task DisposeCoreAsync()
    {
        await StopAsync().ConfigureAwait(false);
        disposed = true;
        if (lifetime is not null)
        {
            await lifetime.CancelAsync().ConfigureAwait(false);
        }

        if (run is not null)
        {
            await ObserveAsync(run).ConfigureAwait(false);
        }

        audio.DataAvailable -= OnAudio;
        audio.Changed -= OnAudioChanged;
        lifetime?.Dispose();
    }
}
