using System.Collections.Concurrent;
using System.Threading.Channels;
using CVC.RealtimeInterpreter.Core.Audio;
using CVC.RealtimeInterpreter.Core.Providers;
using CVC.RealtimeInterpreter.Core.Transcripts;
using Xunit;

namespace CVC.RealtimeInterpreter.Core.Tests;

public sealed class LiveInterpretationSessionTests
{
    [Fact]
    public async Task Context_contains_only_three_earlier_finalized_sources_and_resets_on_new_run()
    {
        await using Fixture f = await Fixture.CreateAsync();
        await f.StartAsync();
        for (int index = 0; index < 5; index++)
        {
            Guid id = Guid.NewGuid();
            f.Connection.Emit(new(id, 1, new string((char)('A' + index), 450), true, null));
            await UntilAsync(() => f.Pairs.TryGetValue(id, out var pair) && pair.IsTranslationFinal);
        }
        TranscriptionUpdate request = f.Factory.Translation.Requests.Last();
        Assert.Equal(3, request.PreviousContext.Count);
        Assert.Equal(new string('B', 400), request.PreviousContext[0]);
        Assert.Equal(new string('D', 400), request.PreviousContext[2]);

        await f.Session.StopAsync();
        await f.StartAsync();
        Guid fresh = Guid.NewGuid();
        f.Factory.Connections.Last().Emit(new(fresh, 1, "新場次。", true, null));
        await UntilAsync(() => f.Pairs.TryGetValue(fresh, out var pair) && pair.IsTranslationFinal);
        Assert.Empty(f.Factory.Translation.Requests.Last().PreviousContext);
    }

    [Fact]
    public async Task Context_excludes_future_and_provisional_source_even_with_reordered_arrival()
    {
        await using Fixture f = await Fixture.CreateAsync();
        await f.StartAsync();
        Guid later = Guid.NewGuid();
        f.Connection.Emit(new(later, 1, "後文。", true, null, 3));
        await UntilAsync(() => f.Pairs.TryGetValue(later, out var pair) && pair.IsTranslationFinal);
        Guid provisional = Guid.NewGuid();
        f.Connection.Emit(new(provisional, 1, "未定稿", false, null, 1));
        await UntilAsync(() => f.Factory.Translation.Requests.Any(item => item.SegmentId == provisional));
        Guid current = Guid.NewGuid();
        f.Connection.Emit(new(current, 1, "目前。", true, null, 2));
        await UntilAsync(() => f.Pairs.TryGetValue(current, out var pair) && pair.IsTranslationFinal);
        Assert.Empty(f.Factory.Translation.Requests.Last(item => item.SegmentId == current).PreviousContext);
    }

    [Fact]
    public async Task History_preserving_retry_keeps_same_session_context()
    {
        await using Fixture f = await Fixture.CreateAsync();
        await f.StartAsync();
        Guid first = Guid.NewGuid();
        f.Connection.Emit(new(first, 1, "因著信。", true, null));
        await UntilAsync(() => f.Pairs.TryGetValue(first, out var pair) && pair.IsTranslationFinal);
        await f.Session.StopAsync(preserveHistory: true);
        await f.StartAsync();
        Guid next = Guid.NewGuid();
        f.Factory.Connections.Last().Emit(new(next, 1, "我們得救。", true, null));
        await UntilAsync(() => f.Pairs.TryGetValue(next, out var pair) && pair.IsTranslationFinal);
        Assert.Equal("因著信。", Assert.Single(f.Factory.Translation.Requests.Last().PreviousContext));
    }

    [Fact]
    public async Task Semantic_buffer_keeps_English_provisional_until_joined_source_is_final()
    {
        await using Fixture f = await Fixture.CreateAsync(TimeSpan.FromSeconds(2));
        await f.StartAsync();
        Guid id = Guid.NewGuid();
        f.Connection.Emit(new(id, 1, "神愛我們的心，我們", true, null, 1));
        await UntilAsync(() => f.Pairs.TryGetValue(id, out var pair) && pair.English != "…");
        Assert.False(f.Pairs[id].IsFinal);
        Assert.False(f.Pairs[id].IsTranslationFinal);
        f.Connection.Emit(new(Guid.NewGuid(), 1, "也知道，也信。", true, null, 2));
        await UntilAsync(() => f.Pairs[id].Mandarin.EndsWith("…") && f.Pairs[id].Mandarin.Contains("也信"));
        await f.Session.StopAsync();
        Assert.True(f.Pairs[id].IsTranslationFinal);
        Assert.Single(f.Pairs);
        Assert.Equal("神愛我們的心，我們也知道，也信。", f.Pairs[id].Mandarin);
    }

    [Fact]
    public async Task Stop_flushes_completed_recognition_without_waiting_for_semantic_deadline()
    {
        await using Fixture f = await Fixture.CreateAsync(TimeSpan.FromSeconds(2));
        await f.StartAsync();
        Guid id = Guid.NewGuid();
        f.Connection.Emit(new(id, 1, "因著信", true, null));
        await UntilAsync(() => f.Pairs.ContainsKey(id));
        await f.Session.StopAsync();
        Assert.True(f.Pairs[id].IsFinal);
        Assert.True(f.Pairs[id].IsTranslationFinal);
        Assert.Null(f.Session.Snapshot.Failure);
    }

    [Fact]
    public async Task Transcript_can_only_be_cleared_when_session_is_inactive()
    {
        await using Fixture f = await Fixture.CreateAsync();
        await f.StartAsync();
        Guid id = Guid.NewGuid();
        f.Connection.Emit(new(id, 1, "待清除的文字", true, null));
        await UntilAsync(() => f.Pairs.TryGetValue(id, out var pair) && pair.IsTranslationFinal);
        f.Session.HistoryReset += f.Pairs.Clear;

        Assert.False(f.Session.TryClearHistory());
        Assert.Single(f.Pairs);
        await f.Session.StopAsync();
        Assert.True(f.Session.TryClearHistory());
        Assert.Empty(f.Pairs);
    }

    [Fact]
    public async Task Final_source_with_previous_partial_English_is_not_ready_for_speech_until_final_translation()
    {
        await using Fixture f = await Fixture.CreateAsync();
        TaskCompletionSource<TranslationResult> final = new(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Factory.Translation.Handler = (source, token) => source.IsFinal
            ? final.Task.WaitAsync(token)
            : Task.FromResult(new TranslationResult(source.SegmentId, source.Revision, "Temporary English", null));
        await f.StartAsync();
        Guid id = Guid.NewGuid();
        f.Connection.Emit(new(id, 1, "暫存中文", false, null));
        await UntilAsync(() => f.Pairs.TryGetValue(id, out var pair) && pair.English == "Temporary English…");
        Assert.False(f.Pairs[id].IsTranslationFinal);

        f.Connection.Emit(new(id, 2, "完整中文。", true, null));
        await UntilAsync(() => f.Pairs[id].IsFinal);
        Assert.Equal("Temporary English…", f.Pairs[id].English);
        Assert.False(f.Pairs[id].IsTranslationFinal);

        final.SetResult(new(id, 2, "Final English.", null));
        await UntilAsync(() => f.Pairs[id].English == "Final English.");
        Assert.True(f.Pairs[id].IsTranslationFinal);
    }

    [Fact]
    public async Task Empty_final_transcription_retracts_its_partial_pair()
    {
        await using Fixture f = await Fixture.CreateAsync();
        await f.StartAsync();
        Guid id = Guid.NewGuid();
        f.Connection.Emit(new(id, 1, "暫存辨識", false, null));
        await UntilAsync(() => f.Pairs.ContainsKey(id));
        f.Connection.Emit(new(id, 2, "", true, null));
        await UntilAsync(() => !f.Pairs.ContainsKey(id));
        Assert.Empty(f.Pairs);
    }

    [Fact]
    public async Task Missing_key_does_not_start_capture_or_clear_history()
    {
        await using Fixture f = await Fixture.CreateAsync();
        f.Factory.Error = new(LiveAiFailure.MissingKey, ProviderCapability.Stt);
        int resets = 0;
        f.Session.HistoryReset += () => resets++;
        await f.Session.StartAsync(new());
        Assert.Equal(LiveAiFailure.MissingKey, f.Session.Snapshot.Failure);
        Assert.Equal(LiveSessionState.Error, f.Session.Snapshot.State);
        Assert.Equal(0, resets);
        Assert.Null(f.Backend.Source);
    }

    [Fact]
    public async Task Partials_replace_the_same_pair_and_final_translation_replaces_partial_English()
    {
        await using Fixture f = await Fixture.CreateAsync();
        await f.StartAsync();
        Guid id = Guid.NewGuid();
        f.Connection.Emit(new(id, 1, "欢迎 Jesus", false, null));
        await UntilAsync(() => f.Pairs.TryGetValue(id, out var pair) && pair.English == "English: 欢迎 Jesus…");
        Assert.Equal("歡迎 Jesus…", f.Pairs[id].Mandarin);
        f.Connection.Emit(new(id, 2, "欢迎 Jesus。", true, null));
        await UntilAsync(() => f.Pairs[id].English == "English: 欢迎 Jesus。");
        Assert.Single(f.Pairs);
        Assert.True(f.Pairs[id].IsFinal);
        Assert.False(f.Pairs[id].MandarinLowConfidence);
        await f.Session.StopAsync();
        Assert.Equal(AudioInputState.Ready, f.Audio.Snapshot.State);
        Assert.Equal(LiveSessionState.Stopped, f.Session.Snapshot.State);
    }

    [Fact]
    public async Task Without_a_translation_service_only_Mandarin_is_shown_and_nothing_is_translated()
    {
        await using Fixture f = await Fixture.CreateAsync(TimeSpan.FromSeconds(2));
        f.Factory.WithoutTranslation = true;
        await f.StartAsync();
        Guid id = Guid.NewGuid();
        f.Connection.Emit(new(id, 1, "欢迎 Jesus，神愛我們。", true, null, 1));
        await UntilAsync(() => f.Pairs.TryGetValue(id, out var pair) && !pair.IsFinal);
        f.Connection.Emit(new(Guid.NewGuid(), 1, "我們的心在此就顯明了。", true, null, 2));
        await f.Session.StopAsync();
        Assert.Single(f.Pairs);
        Assert.Equal("歡迎 Jesus，神愛我們的心在此就顯明了。", f.Pairs[id].Mandarin);
        Assert.Equal(string.Empty, f.Pairs[id].English);
        Assert.False(f.Pairs[id].IsTranslationFinal);
        Assert.Empty(f.Factory.Translation.Requests);
        Assert.Null(f.Session.Snapshot.TranslationFailure);
        await f.Session.StopAsync();
        Assert.Equal(LiveSessionState.Stopped, f.Session.Snapshot.State);
    }

    [Fact]
    public async Task Late_partial_translation_cannot_overwrite_final_source_or_English()
    {
        await using Fixture f = await Fixture.CreateAsync();
        TaskCompletionSource<TranslationResult> partial = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Guid id = Guid.NewGuid();
        f.Factory.Translation.Handler = (source, token) =>
        {
            if (!source.IsFinal)
            {
                started.TrySetResult();
                return partial.Task.WaitAsync(token);
            }

            return Task.FromResult(new TranslationResult(id, source.Revision, "Final English", null));
        };
        await f.StartAsync();
        f.Connection.Emit(new(id, 1, "半句", false, null));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        f.Connection.Emit(new(id, 2, "完整句子。", true, null));
        await UntilAsync(() => f.Pairs[id].IsFinal);
        partial.SetResult(new(id, 1, "Obsolete English", null));
        await UntilAsync(() => f.Pairs[id].English == "Final English");
        Assert.Equal(2, f.Pairs[id].Revision);
    }

    [Fact]
    public async Task Source_order_survives_out_of_order_completion_and_current_line_stays_newest()
    {
        await using Fixture f = await Fixture.CreateAsync();
        await f.StartAsync();
        Guid earlier = Guid.NewGuid();
        Guid later = Guid.NewGuid();
        f.Connection.Emit(new(later, 1, "第二句", true, null, 2));
        f.Connection.Emit(new(earlier, 1, "第一句", true, null, 1));
        await UntilAsync(() => f.Pairs.Count == 2);
        Assert.Equal(1, f.Pairs[earlier].Sequence);
        Assert.Equal(2, f.Pairs[later].Sequence);
        Assert.True(f.Pairs[later].IsCurrent);
        Assert.False(f.Pairs[earlier].IsCurrent);
    }

    [Fact]
    public async Task Translation_quota_failure_keeps_Mandarin_and_does_not_retry_old_text()
    {
        await using Fixture f = await Fixture.CreateAsync();
        f.Factory.Translation.Handler = (_, _) => Task.FromException<TranslationResult>(
            new LiveAiException(LiveAiFailure.QuotaExceeded, ProviderCapability.Translation));
        await f.StartAsync();
        Guid first = Guid.NewGuid();
        f.Connection.Emit(new(first, 1, "中文保留", true, null));
        await UntilAsync(() => f.Session.Snapshot.TranslationFailure == LiveAiFailure.QuotaExceeded);
        Guid second = Guid.NewGuid();
        f.Connection.Emit(new(second, 1, "後續中文", true, null));
        await UntilAsync(() => f.Pairs.ContainsKey(second));
        Assert.Equal(LiveSessionState.Running, f.Session.Snapshot.State);
        Assert.Contains("unavailable", f.Pairs[first].English);
        Assert.False(f.Pairs[first].IsTranslationFinal);
        Assert.Equal("中文保留", f.Pairs[first].Mandarin);
        Assert.Single(f.Factory.Translation.Requests);
        f.Factory.Translation.Handler = null;
        f.Session.RetryTranslation();
        Guid newest = Guid.NewGuid();
        f.Connection.Emit(new(newest, 1, "最新", true, null));
        await UntilAsync(() => f.Pairs.TryGetValue(newest, out var pair) && pair.English == "English: 最新");
        Assert.Equal(2, f.Factory.Translation.Requests.Count);
        Assert.Contains("unavailable", f.Pairs[first].English);
    }

    [Fact]
    public async Task Reconnect_discards_outage_audio_and_unfinished_text_but_keeps_final_history()
    {
        await using Fixture f = await Fixture.CreateAsync();
        TaskCompletionSource reconnect = new(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Factory.Configure = (connection, number) => connection.ConnectGate = number == 2 ? reconnect.Task : null;
        await f.StartAsync();
        Guid final = Guid.NewGuid();
        Guid partial = Guid.NewGuid();
        f.Connection.Emit(new(final, 1, "已完成", true, null));
        f.Connection.Emit(new(partial, 1, "未完成", false, null));
        await UntilAsync(() => f.Pairs.Count == 2);
        f.Backend.Source!.Emit(1);
        await UntilAsync(() => f.Connection.Frames.Count == 1);
        f.Connection.Fail(new(LiveAiFailure.Network, ProviderCapability.Stt));
        await UntilAsync(() => f.Factory.Connections.Count == 2);
        f.Backend.Source.Emit(9);
        reconnect.SetResult();
        await UntilAsync(() => f.Session.Snapshot.State == LiveSessionState.Running);
        FakeConnection replacement = f.Factory.Connections.Last();
        f.Backend.Source.Emit(2);
        await UntilAsync(() => replacement.Frames.Count == 1);
        Assert.Equal(2, replacement.Frames.Single()[0]);
        Assert.True(f.Pairs.ContainsKey(final));
        Assert.False(f.Pairs.ContainsKey(partial));
    }

    [Fact]
    public async Task Authentication_failure_requires_manual_retry_without_automatic_reconnect()
    {
        await using Fixture f = await Fixture.CreateAsync();
        await f.StartAsync();
        f.Connection.Fail(new(LiveAiFailure.Authentication, ProviderCapability.Stt));
        await UntilAsync(() => f.Session.Snapshot.State == LiveSessionState.Error && f.Audio.Snapshot.State == AudioInputState.Ready);
        Assert.Single(f.Factory.Connections);
        await f.StartAsync();
        Assert.Equal(2, f.Factory.Connections.Count);
    }

    [Fact]
    public async Task Stop_cancels_slow_finalization_and_removes_partial_text()
    {
        await using Fixture f = await Fixture.CreateAsync();
        f.Factory.Configure = (connection, _) => connection.BlockFinalization = true;
        await f.StartAsync();
        Guid id = Guid.NewGuid();
        f.Connection.Emit(new(id, 1, "未完成", false, null));
        await UntilAsync(() => f.Pairs.ContainsKey(id));
        Task stop = f.Session.StopAsync();
        await UntilAsync(() => f.Audio.Snapshot.State == AudioInputState.Ready);
        await stop.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Empty(f.Pairs);
        Assert.Equal(LiveAiFailure.FinalizationTimeout, f.Session.Snapshot.Failure);
        f.Connection.Emit(new(id, 2, "太晚", true, null));
        Assert.Empty(f.Pairs);
    }

    [Fact]
    public async Task Stop_during_connecting_cancels_without_starting_capture()
    {
        await using Fixture f = await Fixture.CreateAsync();
        f.Factory.Configure = (connection, _) => connection.ConnectGate = new TaskCompletionSource().Task;
        await f.Session.StartAsync(new());
        await f.Session.StopAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Null(f.Backend.Source);
        Assert.Equal(LiveSessionState.Stopped, f.Session.Snapshot.State);
    }

    [Fact]
    public async Task Manual_input_pause_retains_history_but_a_new_stopped_session_clears_it()
    {
        await using Fixture f = await Fixture.CreateAsync();
        await f.StartAsync();
        Guid id = Guid.NewGuid();
        f.Connection.Emit(new(id, 1, "保留", true, null));
        await UntilAsync(() => f.Pairs.ContainsKey(id));
        await f.Session.StopAsync(preserveHistory: true);
        await f.StartAsync();
        Assert.True(f.Pairs.ContainsKey(id));
        await f.Session.StopAsync();
        Assert.Equal("English: 保留", f.Pairs[id].English);
        await f.StartAsync();
        Assert.Empty(f.Pairs);
    }

    [Fact]
    public async Task Slow_audio_upload_reconnects_instead_of_accumulating_an_unbounded_backlog()
    {
        await using Fixture f = await Fixture.CreateAsync();
        TaskCompletionSource reconnect = new(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Factory.Configure = (connection, number) =>
        {
            if (number == 1)
            {
                connection.AppendGate = new TaskCompletionSource().Task;
            }
            else
            {
                connection.ConnectGate = reconnect.Task;
            }
        };
        await f.StartAsync();
        for (int index = 0; index < 25; index++)
        {
            f.Backend.Source!.Emit(1);
        }

        await UntilAsync(() => f.Factory.Connections.Count == 2);
        Assert.Equal("audio_upload_queue_full", f.Session.Snapshot.FailureCode);
        reconnect.SetResult();
        await UntilAsync(() => f.Session.Snapshot.State == LiveSessionState.Running);
        Assert.Empty(f.Factory.Connections.Last().Frames);
        f.Backend.Source!.Emit(2);
        await UntilAsync(() => f.Factory.Connections.Last().Frames.Count == 1);
        Assert.Equal(2, f.Factory.Connections.Last().Frames.Single()[0]);
    }

    [Fact]
    public async Task Concurrent_disposal_is_idempotent_and_stops_capture()
    {
        await using Fixture f = await Fixture.CreateAsync();
        await f.StartAsync();
        await Task.WhenAll(f.Session.DisposeAsync().AsTask(), f.Session.DisposeAsync().AsTask());
        Assert.Equal(AudioInputState.Ready, f.Audio.Snapshot.State);
        await f.Session.DisposeAsync();
    }

    [Fact]
    public async Task Unsupported_audio_stops_instead_of_sending_wrong_format()
    {
        await using Fixture f = await Fixture.CreateAsync();
        await f.StartAsync();
        f.Backend.Source!.Emit(1, new(16000, 1, 16, AudioSampleEncoding.Pcm));
        await UntilAsync(() => f.Session.Snapshot.State == LiveSessionState.Error);
        Assert.Equal(LiveAiFailure.UnsupportedAudio, f.Session.Snapshot.Failure);
        Assert.Empty(f.Connection.Frames);
    }

    [Fact]
    public async Task Empty_audio_frames_are_not_sent_to_the_provider()
    {
        await using Fixture f = await Fixture.CreateAsync();
        await f.StartAsync();
        f.Backend.Source!.EmitEmpty();
        f.Backend.Source.Emit(2);
        await UntilAsync(() => f.Connection.Frames.Any(frame => frame.Length == 2 && frame[0] == 2));
        Assert.Single(f.Connection.Frames);
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(3));
        while (!condition())
        {
            await Task.Delay(5, timeout.Token);
        }
    }

    private sealed class Fixture : IAsyncDisposable
    {
        public FakeBackend Backend { get; } = new();
        public FakeFactory Factory { get; } = new();
        public AudioInputController Audio
        {
            get;
        }
        public LiveInterpretationSession Session
        {
            get;
        }
        public ConcurrentDictionary<Guid, TranscriptSegment> Pairs { get; } = new();
        public FakeConnection Connection => Factory.Connections.First();

        private Fixture(TimeSpan? semanticWait)
        {
            Audio = new(Backend, "mixer");
            Session = new(Audio, Factory, new Normalizer(), TimeSpan.FromMilliseconds(150), TimeSpan.FromMilliseconds(20),
                semanticWait ?? TimeSpan.Zero);
            Session.HistoryReset += Pairs.Clear;
            Session.SegmentChanged += pair => Pairs[pair.Id] = pair;
            Session.SegmentRemoved += id => Pairs.TryRemove(id, out _);
        }

        public static async Task<Fixture> CreateAsync(TimeSpan? semanticWait = null)
        {
            Fixture fixture = new(semanticWait);
            await fixture.Audio.RefreshAsync();
            return fixture;
        }

        public async Task StartAsync()
        {
            await Session.StartAsync(new());
            await UntilAsync(() => Session.Snapshot.State == LiveSessionState.Running);
        }

        public async ValueTask DisposeAsync()
        {
            await Session.DisposeAsync();
            await Audio.DisposeAsync();
        }
    }

    private sealed class Normalizer : ITranscriptNormalizer
    {
        public string Normalize(string text) => text.Replace("欢迎", "歡迎");
    }

    private sealed class FakeFactory : ILiveAiServiceFactory
    {
        public ConcurrentQueue<FakeConnection> Connections { get; } = new();
        public FakeTranslation Translation { get; } = new();
        public LiveAiException? Error
        {
            get; set;
        }
        public Action<FakeConnection, int>? Configure
        {
            get; set;
        }
        public bool WithoutTranslation
        {
            get; set;
        }
        public Task<PreparedLiveAiServices> PrepareAsync(ProviderConfiguration configuration, CancellationToken cancellationToken)
        {
            if (Error is not null)
            {
                throw Error;
            }

            return Task.FromResult(new PreparedLiveAiServices(() =>
            {
                FakeConnection connection = new();
                Connections.Enqueue(connection);
                Configure?.Invoke(connection, Connections.Count);
                return connection;
            }, WithoutTranslation ? null : Translation));
        }
    }

    private sealed class FakeTranslation : ITranslationService
    {
        public Func<TranscriptionUpdate, CancellationToken, Task<TranslationResult>>? Handler
        {
            get; set;
        }
        public ConcurrentQueue<TranscriptionUpdate> Requests { get; } = new();
        public Task<TranslationResult> TranslateAsync(TranscriptionUpdate source, CancellationToken cancellationToken = default)
        {
            Requests.Enqueue(source);
            return Handler?.Invoke(source, cancellationToken) ??
                Task.FromResult(new TranslationResult(source.SegmentId, source.Revision,
                    "English: " + source.Text.Replace("歡迎", "欢迎"), null));
        }
    }

    private sealed class FakeConnection : ILiveTranscriptionConnection
    {
        private readonly Channel<TranscriptionUpdate> updates = Channel.CreateUnbounded<TranscriptionUpdate>();
        public ConcurrentQueue<byte[]> Frames { get; } = new();
        public Task? ConnectGate
        {
            get; set;
        }
        public bool BlockFinalization
        {
            get; set;
        }
        public Task ConnectAsync(CancellationToken token) => ConnectGate?.WaitAsync(token) ?? Task.CompletedTask;
        public Task? AppendGate
        {
            get; set;
        }

        public async Task AppendAsync(ReadOnlyMemory<byte> pcm, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (AppendGate is not null)
            {
                await AppendGate.WaitAsync(token);
            }

            Frames.Enqueue(pcm.ToArray());
        }

        public async Task CompleteInputAsync(CancellationToken token)
        {
            if (BlockFinalization)
            {
                await Task.Delay(Timeout.Infinite, token);
            }

            updates.Writer.TryComplete();
        }

        public void Emit(TranscriptionUpdate update) => updates.Writer.TryWrite(update);
        public void Fail(LiveAiException error) => updates.Writer.TryComplete(error);
        public IAsyncEnumerable<TranscriptionUpdate> ReadUpdatesAsync(CancellationToken token) => updates.Reader.ReadAllAsync(token);
        public ValueTask DisposeAsync()
        {
            updates.Writer.TryComplete();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeBackend : IAudioInputBackend
    {
        public event Action? DevicesChanged { add { } remove { } }
        public FakeSource? Source
        {
            get; private set;
        }
        public Task<IReadOnlyList<AudioInputDevice>> GetDevicesAsync() => Task.FromResult<IReadOnlyList<AudioInputDevice>>([new("mixer", "Mixer")]);
        public Task<IAudioCaptureSource> OpenAsync(string id)
        {
            Source = new();
            return Task.FromResult<IAudioCaptureSource>(Source);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeSource : IAudioCaptureSource
    {
        public event AudioDataHandler? DataAvailable;
        public event Action<AudioInputFailure?>? Stopped { add { } remove { } }
        public void Emit(byte marker, AudioInputFormat? format = null) => DataAvailable?.Invoke([marker, 0],
            format ?? new(24000, 1, 16, AudioSampleEncoding.Pcm));
        public void EmitEmpty() => DataAvailable?.Invoke(ReadOnlySpan<byte>.Empty,
            new(24000, 1, 16, AudioSampleEncoding.Pcm));
        public Task StartAsync() => Task.CompletedTask;
        public Task StopAsync() => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
