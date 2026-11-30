using CommunityToolkit.Mvvm.Input;
using CVC.RealtimeInterpreter.Core.Providers;
using CVC.RealtimeInterpreter.Core.Transcripts;

namespace CVC.RealtimeInterpreter.Desktop.ViewModels;

public partial class MainViewModel
{
    private LiveInterpretationSession? liveSession;
    private LiveSessionSnapshot liveSnapshot = new(LiveSessionState.Stopped);

    public string RetryAiLabel => UseChinese ? "重試 AI" : "Retry AI";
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
                LiveSessionState.Running => UseChinese ? "即時語音辨識與翻譯中" : "Live speech recognition and translation",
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
                LiveAiFailure.MissingSelection => UseChinese ? "請在設定 → AI 選擇供應商及模型。" : "Choose a provider and model in Settings → AI.",
                LiveAiFailure.MissingKey => UseChinese ? "請在設定 → AI 儲存此供應商的 API 金鑰，再按重試。" : "Save this provider's API key in Settings → AI, then Retry.",
                LiveAiFailure.UnsupportedProvider => UseChinese ? "此服務尚未支援。語音辨識請選 OpenAI gpt-live-transcribe；翻譯請選 OpenAI 或相容服務。" : "Adapter unavailable. Use OpenAI gpt-live-transcribe for speech recognition and OpenAI or compatible translation.",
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
                RefreshLiveLabels();
                NotifyAudioState();
            });
            session.HistoryReset += () => DispatchLive(Segments.Clear);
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
                    Segments[Segments.IndexOf(old)] = segment;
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
        OnPropertyChanged(nameof(LiveStatus));
        OnPropertyChanged(nameof(RetryAiLabel));
        OnPropertyChanged(nameof(ShowRetryAi));
        RetryAiCommand.NotifyCanExecuteChanged();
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
