using CommunityToolkit.Mvvm.ComponentModel;
using CVC.RealtimeInterpreter.Core.Providers;
using CVC.RealtimeInterpreter.Core.Transcripts;

namespace CVC.RealtimeInterpreter.Desktop.ViewModels;

public enum ServiceAvailability
{
    Enabled,
    NotEnabled,
    MissingStt,
    MissingTranslation
}

/// <summary>Home-page status of one service; updated in place so bindings keep their elements.</summary>
public sealed partial class ServiceStatusCard : ObservableObject
{
    public ProviderCapability Role
    {
        get; set;
    }
    public string ShortTitle => Role switch
    {
        ProviderCapability.Stt => "STT",
        ProviderCapability.Translation => "Translate",
        _ => "TTS"
    };

    [ObservableProperty]
    private string statusLabel = string.Empty;
    [ObservableProperty]
    private string title = string.Empty;
    [ObservableProperty]
    private string text = string.Empty;
    [ObservableProperty]
    private bool isEnabled;
}

public partial class MainViewModel
{
    private bool speechActive;

    public string ModuleDragLabel => UseChinese ? "拖曳以移動模組狀態" : "Drag to move module status";

    public IReadOnlyList<ServiceStatusCard> ServiceStatuses
    {
        get;
    } =
        [new ServiceStatusCard(), new ServiceStatusCard(), new ServiceStatusCard()];

    // Speech playback runs only while TTS is selected and translation is available to feed it.
    public bool IsSpeechMode => speechActive;
    public bool SttEnabled => AvailabilityOf(ProviderCapability.Stt) == ServiceAvailability.Enabled;
    public bool TranslationEnabled => AvailabilityOf(ProviderCapability.Translation) == ServiceAvailability.Enabled;

    private ServiceAvailability AvailabilityOf(ProviderCapability role)
    {
        ProviderConfiguration state = Providers?.State ?? new();
        bool stt = state.Stt.Active is not null;
        bool translation = state.Translation.Active is not null;
        return role switch
        {
            ProviderCapability.Stt => stt ? ServiceAvailability.Enabled : ServiceAvailability.NotEnabled,
            ProviderCapability.Translation => !translation ? ServiceAvailability.NotEnabled
                : stt ? ServiceAvailability.Enabled : ServiceAvailability.MissingStt,
            _ => state.SpeechGeneration.Active is null ? ServiceAvailability.NotEnabled
                : AvailabilityOf(ProviderCapability.Translation) == ServiceAvailability.Enabled
                    ? ServiceAvailability.Enabled : ServiceAvailability.MissingTranslation
        };
    }

    private void RefreshServiceStatus()
    {
        ProviderConfiguration state = Providers?.State ?? new();
        ProviderCapability[] roles =
            [ProviderCapability.Stt, ProviderCapability.Translation, ProviderCapability.SpeechGeneration];
        for (int index = 0; index < roles.Length; index++)
        {
            ProviderCapability role = roles[index];
            ServiceAvailability availability = AvailabilityOf(role);
            ServiceStatusCard card = ServiceStatuses[index];
            card.Role = role;
            card.Title = role switch
            {
                ProviderCapability.Stt => UseChinese ? "語音辨識 (STT)" : "Speech recognition (STT)",
                ProviderCapability.Translation => UseChinese ? "翻譯" : "Translation",
                _ => UseChinese ? "語音生成 (TTS)" : "Speech generation (TTS)"
            };
            ServiceModel? active = state.SectionFor(role).Active;
            card.IsEnabled = availability == ServiceAvailability.Enabled;
            card.Text = availability switch
            {
                ServiceAvailability.Enabled => string.IsNullOrWhiteSpace(active?.ModelId) ? active?.Name ?? string.Empty : active.ModelId,
                ServiceAvailability.MissingStt => UseChinese ? "缺少 STT" : "Missing STT",
                ServiceAvailability.MissingTranslation => UseChinese ? "缺少翻譯" : "Missing translation",
                _ => UseChinese ? "未啟用" : "Not enabled"
            };
            card.StatusLabel = card.IsEnabled ? (UseChinese ? "已啟用" : "Enabled") : card.Text;
        }

        OnPropertyChanged(nameof(ModuleDragLabel));
        bool speech = AvailabilityOf(ProviderCapability.SpeechGeneration) == ServiceAvailability.Enabled;
        if (speech != speechActive)
        {
            speechActive = speech;
            ApplySpeechActivation();
        }

        OnPropertyChanged(nameof(IsSpeechMode));
        OnPropertyChanged(nameof(SttEnabled));
        OnPropertyChanged(nameof(TranslationEnabled));
        OnPropertyChanged(nameof(EmptyNotice));
        OnPropertyChanged(nameof(LiveStatus));
        StartAudioCommand.NotifyCanExecuteChanged();
    }

    private void ApplySpeechActivation()
    {
        if (speechActive)
        {
            foreach (TranscriptSegment segment in Segments.Where(IsSpeechReady).ToArray())
            {
                if (segment.SpeechOutputState == SpeechOutputState.Failed)
                {
                    UpdateSpeechFailure(segment.Id, segment.SpeechOutputFailure);
                }
                else
                {
                    QueueSpeech(segment);
                }
            }
        }
        else
        {
            CancelSpeechJobs();
            foreach (TranscriptSegment segment in Segments.Where(item => item.SpeechOutputState is
                SpeechOutputState.Queued or SpeechOutputState.Generating or SpeechOutputState.Playing).ToArray())
            {
                UpdateSpeechState(segment.Id, SpeechOutputState.NotRequested);
            }
        }

        RetrySpeechCommand.NotifyCanExecuteChanged();
    }
}
