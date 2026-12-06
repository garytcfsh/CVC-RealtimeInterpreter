using System.IO;
using CommunityToolkit.Mvvm.Input;
using System.Net.Http;
using System.Runtime.InteropServices;
using CVC.RealtimeInterpreter.Core.Providers;
using CVC.RealtimeInterpreter.Core.Transcripts;
using CVC.RealtimeInterpreter.Core.Audio;

namespace CVC.RealtimeInterpreter.Desktop.ViewModels;

public partial class MainViewModel
{
    private LiveInterpretationSession? liveSession;
    private LiveSessionSnapshot liveSnapshot = new(LiveSessionState.Stopped);

    public string RetryAiLabel => UseChinese ? "重試 AI" : "Retry AI";
    public string SpeechProgressHelp => UseChinese
        ? "淡底色：目前播放的短語；綠色：已播放；刪除線：因靜音略過。單字位置依音訊長度估算；若單字有部分被靜音，整個單字會加刪除線。"
        : "Shading: current phrase. Green: played. Strikethrough: muted. Word positions are estimated from audio duration; muting part of a word strikes the whole word.";
    public bool CanRetryAi => !closing && (liveSnapshot.State == LiveSessionState.Error ||
        liveSnapshot.TranslationFailure is not null) && liveSnapshot.State != LiveSessionState.Finishing;
    public bool ShowRetryAi => liveSnapshot.State == LiveSessionState.Error || liveSnapshot.TranslationFailure is not null;

    public string LiveStatus
    {
        get
        {
            string state = liveSnapshot.State switch
            {
                LiveSessionState.Connecting => UseChinese ? "正在連接 AI…" : "Connecting to AI…",
                LiveSessionState.Running => TranslationEnabled
                    ? (UseChinese ? "即時語音辨識與翻譯中" : "Live speech recognition and translation")
                    : (UseChinese ? "即時語音辨識中（翻譯未啟用）" : "Live speech recognition (translation not enabled)"),
                LiveSessionState.Reconnecting => UseChinese ? "連線中斷，正在自動重連。中斷期間的音訊會略過。" : "Reconnecting automatically. Audio during the outage is skipped.",
                LiveSessionState.Finishing => UseChinese ? "已停止擷取，正在完成文字（最多 5 秒）…" : "Capture stopped; finishing text (up to 5 seconds)…",
                LiveSessionState.Error => UseChinese ? "AI 處理已停止。" : "AI processing stopped.",
                _ => UseChinese ? "AI 尚未啟動" : "AI is stopped"
            };
            LiveAiFailure? failure = liveSnapshot.TranslationFailure ?? liveSnapshot.Failure;
            if (failure is null)
            {
                return state;
            }

            string role = liveSnapshot.TranslationFailure is not null || liveSnapshot.Role == ProviderCapability.Translation
                ? (UseChinese ? "翻譯" : "Translation") : (UseChinese ? "語音辨識" : "Speech recognition");
            string explanation = failure switch
            {
                LiveAiFailure.MissingSelection => UseChinese ? "請在設定 → AI 選擇模型並填寫服務網址。" : "Select a model and endpoint in Settings → AI.",
                LiveAiFailure.MissingKey => UseChinese ? "請在設定 → AI 儲存此供應商的 API 金鑰，再按重試。" : "Save this provider's API key in Settings → AI, then Retry.",
                LiveAiFailure.UnsupportedProvider => UseChinese ? "此服務尚未支援。語音辨識請選 OpenAI gpt-live-transcribe 或 Groq Whisper；翻譯請選 OpenAI 或相容服務。" : "Adapter unavailable. Use OpenAI gpt-live-transcribe or Groq Whisper for speech recognition and OpenAI or compatible translation.",
                LiveAiFailure.Authentication => UseChinese ? "金鑰或權限無效。請更新金鑰並按重試。" : "Key or access rejected. Update the key and Retry.",
                LiveAiFailure.QuotaExceeded => UseChinese ? "額度不足。請確認帳戶付款或額度，再按重試。" : "Quota exhausted. Check billing/credit, then Retry.",
                LiveAiFailure.RateLimited => UseChinese ? "服務要求降低請求頻率。請稍候再重試。" : "Service rate limit reached. Wait before retrying.",
                LiveAiFailure.InvalidRequest => UseChinese ? "服務拒絕此設定。請檢查模型、網址及帳戶權限，再按重試。" : "Service rejected the configuration. Check model, endpoint, and account access, then Retry.",
                LiveAiFailure.InputUnavailable => UseChinese ? "請檢查音訊輸入，準備好後按開始。" : "Check the audio input, then Start when ready.",
                LiveAiFailure.UnsupportedAudio => UseChinese ? "音訊必須為 24 kHz、16-bit 單聲道 PCM。" : "Input must be 24 kHz, 16-bit mono PCM.",
                LiveAiFailure.FinalizationTimeout => UseChinese ? "完成文字逾時；未完成的句子已略過。" : "Finalization timed out; unfinished sentences were dropped.",
                LiveAiFailure.TranslationUnavailable => UseChinese ? "翻譯未能及時完成，中文會繼續顯示。" : "Translation could not keep up; Mandarin continues.",
                _ => UseChinese ? "連線暫時無法使用。後續文字將自動嘗試翻譯，已略過的內容不會補譯。" : "Connection unavailable. New text will be attempted automatically; missed translations are not replayed."
            };
            string? diagnosticCode = liveSnapshot.TranslationFailure is not null
                ? liveSnapshot.TranslationFailureCode : liveSnapshot.FailureCode;
            string? diagnosticParameter = liveSnapshot.TranslationFailure is not null
                ? liveSnapshot.TranslationFailureParameter : liveSnapshot.FailureParameter;
            if (diagnosticCode is not null || diagnosticParameter is not null)
            {
                string details = string.Join(UseChinese ? "；" : "; ",
                    new[]
                    {
                        diagnosticCode is null ? null : (UseChinese ? $"錯誤碼：{diagnosticCode}" : $"code: {diagnosticCode}"),
                        diagnosticParameter is null ? null : (UseChinese ? $"欄位：{diagnosticParameter}" : $"field: {diagnosticParameter}")
                    }.Where(value => value is not null));
                explanation += UseChinese ? $"（{details}）" : $" ({details})";
            }

            return $"{state} · {role}: {explanation}";
        }
    }

    private void InitializeLiveSession(LiveInterpretationSession? session)
    {
        liveSession = session;
        if (session is not null)
        {
            session.Changed += snapshot => DispatchLive(() =>
            {
                liveSnapshot = snapshot;
                if (snapshot.State is LiveSessionState.Finishing or LiveSessionState.Stopped or LiveSessionState.Error)
                {
                    CancelSpeechJobs();
                }
                RefreshLiveLabels();
                NotifyAudioState();
            });
            session.HistoryReset += () => DispatchLive(() =>
            {
                CancelSpeechJobs();
                Segments.Clear();
            });
            session.SegmentChanged += segment => DispatchLive(() =>
            {
                TranscriptSegment? old = Segments.FirstOrDefault(item => item.Id == segment.Id);
                if (old is null)
                {
                    int index = 0;
                    while (index < Segments.Count && Segments[index].Sequence < segment.Sequence)
                    {
                        index++;
                    }

                    Segments.Insert(index, segment);
                }
                else
                {
                    if (old.English == segment.English)
                    {
                        segment = segment with
                        {
                            SpeechOutputState = old.SpeechOutputState,
                            SpeechOutputFailure = old.SpeechOutputFailure,
                            SpeechStatusLabel = old.SpeechStatusLabel,
                            CanRetrySpeech = old.CanRetrySpeech,
                            SpeechProgress = old.SpeechProgress
                        };
                    }

                    Segments[Segments.IndexOf(old)] = segment;
                }

                if (IsSpeechMode && IsSpeechReady(segment) &&
                    liveSnapshot.State is LiveSessionState.Running or LiveSessionState.Reconnecting)
                {
                    QueueSpeech(segment);
                }
            });
            session.SegmentRemoved += id => DispatchLive(() =>
            {
                TranscriptSegment? old = Segments.FirstOrDefault(item => item.Id == id);
                if (old is not null)
                {
                    Segments.Remove(old);
                }
            });
        }
    }

    private void DispatchLive(Action action)
    {
        // Always enqueue: Core can raise events while holding its state lock.
        audioDispatcher.BeginInvoke(() =>
        {
            if (!closing)
            {
                action();
            }
        });
    }

    private void RefreshLiveLabels()
    {
        OnPropertyChanged(nameof(SpeechProgressHelp));
        OnPropertyChanged(nameof(LiveStatus));
        OnPropertyChanged(nameof(RetryAiLabel));
        OnPropertyChanged(nameof(ShowRetryAi));
        RetryAiCommand.NotifyCanExecuteChanged();
    }

    private static bool IsSpeechReady(TranscriptSegment segment) => segment.IsFinal && segment.IsTranslationFinal &&
        !string.IsNullOrWhiteSpace(segment.English) && segment.English != "…";

    private void QueueSpeech(TranscriptSegment segment)
    {
        if (speechOutputTester is null || closing || !IsSpeechMode || !IsSpeechReady(segment) ||
            segment.SpeechOutputState is SpeechOutputState.Played or SpeechOutputState.Failed)
        {
            return;
        }

        CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(speechLifetime.Token);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task task;
        lock (speechSync)
        {
            if (!speechRequested.Add(segment.Id))
            {
                cancellation.Dispose();
                return;
            }

            speechJobs[segment.Id] = cancellation;
            Task preceding = speechQueueTail;
            Task preparation = speechPreparationTail;
            TaskCompletionSource prepared = new(TaskCreationOptions.RunContinuationsAsynchronously);
            speechPreparationTail = prepared.Task;
            task = Task.Run(async () =>
            {
                await release.Task.ConfigureAwait(false);
                await SpeakAsync(segment, preceding, preparation, prepared, cancellation.Token).ConfigureAwait(false);
            });
            speechQueueTail = task;
            speechTasks.Add(task);
        }

        UpdateSpeechState(segment.Id, SpeechOutputState.Queued, cancellation.Token);
        release.SetResult();

        _ = task.ContinueWith(_ =>
        {
            lock (speechSync)
            {
                speechTasks.Remove(task);
                if (speechJobs.TryGetValue(segment.Id, out CancellationTokenSource? active) &&
                    ReferenceEquals(active, cancellation))
                {
                    speechJobs.Remove(segment.Id);
                    speechRequested.Remove(segment.Id);
                }
            }

            cancellation.Dispose();
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private async Task SpeakAsync(TranscriptSegment segment, Task preceding, Task preparation,
        TaskCompletionSource prepared, CancellationToken cancellationToken)
    {
        SpeechTextProgress textProgress = new(segment.English);
        bool slotAcquired = false;
        try
        {
            await preparation.ConfigureAwait(false);
            await speechPrefetchSlots.WaitAsync(cancellationToken).ConfigureAwait(false);
            slotAcquired = true;
            prepared.TrySetResult();
            cancellationToken.ThrowIfCancellationRequested();
            UpdateSpeechState(segment.Id, SpeechOutputState.Generating, cancellationToken);
            ReadOnlyMemory<byte> audio = await speechOutputTester!.SynthesizeAsync(Providers.State, segment, Voice,
                cancellationToken).ConfigureAwait(false);
            UpdateSpeechState(segment.Id, SpeechOutputState.Queued, cancellationToken);
            await preceding.ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            await speechOutputTester.PlayAsync(audio, audioOutputDeviceId, cancellationToken,
                () => UpdateSpeechState(segment.Id, SpeechOutputState.Playing, cancellationToken),
                progress => DispatchLive(() =>
                {
                    TranscriptSegment? current = Segments.FirstOrDefault(item => item.Id == segment.Id);
                    if (cancellationToken.IsCancellationRequested || current is null || current.English != segment.English)
                    {
                        return;
                    }

                    if (!ReferenceEquals(current.SpeechProgress, textProgress))
                    {
                        Segments[Segments.IndexOf(current)] = current with
                        {
                            SpeechProgress = textProgress
                        };
                    }

                    textProgress.Advance(progress);
                })).ConfigureAwait(false);
            if (!cancellationToken.IsCancellationRequested)
            {
                UpdateSpeechState(segment.Id, SpeechOutputState.Played, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (LiveAiException exception)
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                UpdateSpeechFailure(segment.Id, ToSpeechFailure(exception.Failure), cancellationToken);
            }
        }
        catch (Exception exception) when (exception is IOException or HttpRequestException or
            UnauthorizedAccessException or InvalidOperationException or NotSupportedException or COMException)
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                UpdateSpeechFailure(segment.Id, SpeechOutputFailure.Playback, cancellationToken);
            }
        }
        finally
        {
            await preparation.ConfigureAwait(false);
            prepared.TrySetResult();
            // A failed or canceled sentence must not allow later playback to overtake its predecessor.
            await preceding.ConfigureAwait(false);
            if (slotAcquired)
            {
                speechPrefetchSlots.Release();
            }

            DispatchLive(textProgress.Finish);
        }
    }

    private static SpeechOutputFailure ToSpeechFailure(LiveAiFailure failure) => failure switch
    {
        LiveAiFailure.MissingSelection => SpeechOutputFailure.NotConfigured,
        LiveAiFailure.MissingKey => SpeechOutputFailure.MissingKey,
        LiveAiFailure.UnsupportedProvider => SpeechOutputFailure.UnsupportedProvider,
        LiveAiFailure.Authentication => SpeechOutputFailure.Authentication,
        LiveAiFailure.QuotaExceeded => SpeechOutputFailure.QuotaExceeded,
        LiveAiFailure.RateLimited => SpeechOutputFailure.RateLimited,
        LiveAiFailure.InvalidRequest => SpeechOutputFailure.InvalidRequest,
        _ => SpeechOutputFailure.Network
    };

    private void UpdateSpeechFailure(Guid id, SpeechOutputFailure failure, CancellationToken cancellationToken = default)
    {
        DispatchLive(() =>
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                ReplaceSpeechState(id, SpeechOutputState.Failed, SpeechFailureLabel(failure), true, failure);
            }
        });
    }

    private void UpdateSpeechState(Guid id, SpeechOutputState state, CancellationToken cancellationToken = default)
    {
        DispatchLive(() =>
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                ReplaceSpeechState(id, state, SpeechLabel(state, SpeechOutputFailure.None),
                    state == SpeechOutputState.Failed);
            }
        });
    }

    private void ReplaceSpeechState(Guid id, SpeechOutputState state, string label, bool canRetry,
        SpeechOutputFailure failure = SpeechOutputFailure.None)
    {
        TranscriptSegment? segment = Segments.FirstOrDefault(item => item.Id == id);
        if (segment is null)
        {
            return;
        }

        int index = Segments.IndexOf(segment);
        Segments[index] = segment with
        {
            SpeechOutputState = state,
            SpeechOutputFailure = failure,
            SpeechStatusLabel = label,
            CanRetrySpeech = IsSpeechMode && canRetry,
            SpeechProgress = state == SpeechOutputState.Generating ? null : segment.SpeechProgress
        };
        RetrySpeechCommand.NotifyCanExecuteChanged();
    }

    private string SpeechLabel(SpeechOutputState state, SpeechOutputFailure failure) =>
        state == SpeechOutputState.Failed ? SpeechFailureLabel(failure) : state switch
        {
            SpeechOutputState.Queued => UseChinese ? "語音排隊中…" : "Speech queued…",
            SpeechOutputState.Generating => UseChinese ? "語音生成中…" : "Generating speech…",
            SpeechOutputState.Playing => UseChinese ? "播放中…" : "Playing…",
            SpeechOutputState.Played => UseChinese ? "已播放" : "Played",
            _ => IsSpeechMode ? (UseChinese ? "尚未播放" : "Not played") : string.Empty
        };

    private string SpeechFailureLabel(SpeechOutputFailure failure)
    {
        string explanation = failure switch
        {
            SpeechOutputFailure.NotConfigured => UseChinese ? "尚未設定語音生成服務。" : "Speech generation is not configured.",
            SpeechOutputFailure.MissingKey => UseChinese ? "尚未儲存語音服務的 API 金鑰。" : "No API key is saved for the speech provider.",
            SpeechOutputFailure.UnsupportedProvider => UseChinese ? "此語音服務尚未支援。" : "This speech provider is not supported.",
            SpeechOutputFailure.Authentication => UseChinese ? "語音服務拒絕此金鑰或權限。" : "The speech provider rejected the key or access.",
            SpeechOutputFailure.QuotaExceeded => UseChinese ? "語音服務帳戶額度不足。" : "The speech provider quota is exhausted.",
            SpeechOutputFailure.RateLimited => UseChinese ? "語音服務要求降低請求頻率。" : "The speech provider rate limit was reached.",
            SpeechOutputFailure.InvalidRequest => UseChinese ? "語音服務拒絕此模型或文字。" : "The speech provider rejected the model or text.",
            SpeechOutputFailure.Playback => UseChinese ? "請檢查 Windows 音訊輸出裝置。" : "Check the Windows audio output device.",
            _ => UseChinese ? "無法連線至語音生成服務。" : "Could not connect to the speech provider."
        };
        return (UseChinese ? "語音失敗：" : "Speech failed: ") + explanation;
    }

    private bool CanRetrySpeech(TranscriptSegment? segment) => !closing && IsSpeechMode &&
        segment?.SpeechOutputState == SpeechOutputState.Failed;

    [RelayCommand(CanExecute = nameof(CanRetrySpeech))]
    private Task RetrySpeechAsync(TranscriptSegment segment)
    {
        lock (speechSync)
        {
            speechRequested.Remove(segment.Id);
        }

        QueueSpeech(segment with
        {
            SpeechOutputState = SpeechOutputState.NotRequested,
            SpeechOutputFailure = SpeechOutputFailure.None,
            CanRetrySpeech = false
        });
        return Task.CompletedTask;
    }

    private void CancelSpeechJobs()
    {
        lock (speechSync)
        {
            speechRequested.Clear();
            foreach (CancellationTokenSource cancellation in speechJobs.Values)
            {
                cancellation.Cancel();
            }
        }

        foreach (TranscriptSegment segment in Segments)
        {
            segment.SpeechProgress?.Finish();
        }
    }

    [RelayCommand(CanExecute = nameof(CanRetryAi))]
    private async Task RetryAiAsync()
    {
        if (liveSession is null)
        {
            return;
        }

        if (liveSnapshot.State == LiveSessionState.Error)
        {
            await Providers.FlushCredentialsAsync();
            await liveSession.StartAsync(Providers.State);
        }
        else
        {
            // Restart with freshly read keys/configuration while preserving the existing history.
            await liveSession.StopAsync(preserveHistory: true);
            await Providers.FlushCredentialsAsync();
            await liveSession.StartAsync(Providers.State);
        }
    }
}
