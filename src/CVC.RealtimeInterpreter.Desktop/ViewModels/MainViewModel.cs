using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CVC.RealtimeInterpreter.Core.Configuration;
using CVC.RealtimeInterpreter.Core.Audio;
using CVC.RealtimeInterpreter.Core.Transcripts;
using CVC.RealtimeInterpreter.Core.Providers;
using CVC.RealtimeInterpreter.Desktop.Services;

namespace CVC.RealtimeInterpreter.Desktop.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly ISettingsStore settingsStore;
    private AppSettings settings;
    private readonly SemaphoreSlim saveGate = new(1, 1);
    private Task speechQueueTail = Task.CompletedTask;
    private Task speechPreparationTail = Task.CompletedTask;
    private readonly SemaphoreSlim speechPrefetchSlots = new(2, 2);
    private readonly object speechSync = new();
    private readonly HashSet<Guid> speechRequested = [];
    private readonly Dictionary<Guid, CancellationTokenSource> speechJobs = [];
    private readonly HashSet<Task> speechTasks = [];
    private readonly CancellationTokenSource speechLifetime = new();
    private readonly SpeechOutputTester? speechOutputTester;
    private readonly IAudioOutputDeviceProvider? audioOutputDeviceProvider;
    private string? audioOutputDeviceId;
    private bool updatingOutputOptions;
    private string? audioOutputError;
    private bool saveInProgress;
    private bool savePending;

    public MainViewModel(AppSettings settings, ISettingsStore settingsStore, IStorageLocations locations, string? error,
        AudioInputController? audioInput = null, IProviderCredentialStore? credentials = null,
        LiveInterpretationSession? liveSession = null, LiveAiSettingsChecker? settingsChecker = null,
        AudioFileSttTester? audioFileSttTester = null, SpeechOutputTester? speechOutputTester = null,
        IAudioOutputDeviceProvider? audioOutputDeviceProvider = null)
    {
        this.settings = settings;
        this.settingsStore = settingsStore;
        this.speechOutputTester = speechOutputTester;
        this.audioOutputDeviceProvider = audioOutputDeviceProvider;
        audioOutputDeviceId = settings.AudioOutputDeviceId;
        DataDirectory = locations.DataDirectory;
        theme = settings.Theme;
        language = settings.Language;
        transcriptFontSize = settings.TranscriptFontSize;
        staleAudioSeconds = settings.StaleAudioSeconds;
        voice = settings.Voice;
        settingsStatus = error ?? string.Empty;
        RefreshOptionLabels();
        InitializeAudioOutputOptions();
        InitializeAudio(audioInput);
        Providers = new(settings.Providers ?? ProviderCatalog.CreateDefaults(), credentials ?? new UnavailableCredentialStore(),
            configuration =>
            {
                this.settings = this.settings with
                {
                    Providers = configuration
                };
                UpdateSettings();
                RefreshServiceStatus();
            }, UseChinese, settingsChecker, audioFileSttTester, speechOutputTester, () => Voice,
            () => audioOutputDeviceId);
        RefreshServiceStatus();
        InitializeLiveSession(liveSession);
        Segments.CollectionChanged += (_, _) => ClearTranscriptCommand.NotifyCanExecuteChanged();
    }

    public ProviderSettingsViewModel Providers
    {
        get;
    }

    public ObservableCollection<TranscriptSegment> Segments { get; } = [];
    public string DataDirectory
    {
        get;
    }
    public IReadOnlyList<SettingOption<ThemePreference>> ThemeOptions
    {
        get;
    } =
    [
        new(ThemePreference.System, "System"),
        new(ThemePreference.Dark, "Dark"),
        new(ThemePreference.Light, "Light")
    ];

    public IReadOnlyList<SettingOption<InterfaceLanguage>> LanguageOptions
    {
        get;
    } =
    [
        new(InterfaceLanguage.System, "Follow Windows"),
        new(InterfaceLanguage.English, "English"),
        new(InterfaceLanguage.TraditionalChinese, "繁體中文")
    ];

    public IReadOnlyList<SettingOption<SpeechVoice>> VoiceOptions
    {
        get;
    } =
    [
        new(SpeechVoice.Male, "Male"),
        new(SpeechVoice.Female, "Female")
    ];

    [ObservableProperty]
    private ThemePreference theme;

    [ObservableProperty]
    private InterfaceLanguage language;

    [ObservableProperty]
    private SpeechVoice voice;

    [ObservableProperty]
    private double transcriptFontSize;

    [ObservableProperty]
    private IReadOnlyList<AudioOutputDevice> audioOutputDevices = [];

    [ObservableProperty]
    private AudioOutputDevice? selectedAudioOutputDevice;

    [ObservableProperty]
    private int staleAudioSeconds;

    [ObservableProperty]
    private string settingsStatus;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentPageTitle))]
    [NotifyPropertyChangedFor(nameof(CurrentPageInformation))]
    private bool isSettingsPage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentPageTitle))]
    [NotifyPropertyChangedFor(nameof(CurrentPageInformation))]
    private bool isAiSettingsPage;

    public string CurrentPageInformation => IsAiSettingsPage ? ProviderNotice : IsSettingsPage ? SaveNotice : PreviewNotice;

    public string CurrentPageTitle => IsAiSettingsPage
        ? $"{SettingsTitle} / {AiLabel}"
        : IsSettingsPage ? $"{SettingsTitle} / {GeneralLabel}" : HomeLabel;

    public bool UseChinese => Language == InterfaceLanguage.TraditionalChinese ||
        (Language == InterfaceLanguage.System &&
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("zh", StringComparison.OrdinalIgnoreCase));

    public string HomeLabel => UseChinese ? "主頁" : "Home";
    public string LiveTitle => UseChinese ? "即時口譯" : "Live interpretation";
    public string SettingsTitle => UseChinese ? "設定" : "Settings";
    public string GeneralLabel => UseChinese ? "一般" : "General";
    public string AiLabel => "AI";
    public string PreviewNotice => UseChinese
        ? "開始後，音訊會傳送至已啟用的語音辨識服務；若已啟用翻譯，辨識文字會傳送至翻譯服務；若再啟用語音生成，英文翻譯會傳送至語音生成服務並播放。在設定 → AI 不選擇模型，即不啟用該功能。音訊不會儲存；文字可按「儲存文字」匯出，尚未自動存檔。"
        : "Start sends audio to the enabled speech recognition service. Recognized text goes to translation when it is enabled, and English translations are sent to speech generation and played when that is enabled too. A service with no model selected in Settings → AI is not enabled. Audio is not recorded; use Save text to export transcripts; automatic saving is not enabled.";
    public string SaveTranscriptLabel => UseChinese ? "儲存文字" : "Save text";
    public string ReturnToLiveLabel => UseChinese ? "返回最新句子" : "Return to live";
    public string ClearTranscriptLabel => UseChinese ? "清除" : "Clear";
    public string ClearTranscriptHint => UseChinese ? "停止後清除首頁逐字稿" : "Clear the Home transcript after stopping";
    public string RetrySpeechLabel => UseChinese ? "重試語音" : "Retry speech";
    public string StartLabel => UseChinese ? "開始" : "Start";
    public string StopLabel => UseChinese ? "停止" : "Stop";
    public string PageInformationLabel => UseChinese ? "頁面說明" : "Page information";
    public string ThemeLabel => UseChinese ? "佈景主題" : "Theme";
    public string LanguageLabel => UseChinese ? "介面語言" : "Interface language";
    public string TextSizeLabel => UseChinese ? "文字大小（兩欄同步）" : "Text size (both columns)";
    public string VoiceLabel => UseChinese ? "美式英語聲音" : "American English voice";
    public string StaleLabel => UseChinese ? "過期語音門檻（秒）" : "Stale audio threshold (seconds)";
    public string StorageLabel => UseChinese ? "資料儲存位置" : "Data location";
    public string ProviderNotice => UseChinese
        ? "語音辨識支援 OpenAI gpt-live-transcribe 與 Groq Whisper（短分段更新）。翻譯支援 OpenAI 或相容的 Chat Completions 服務。語音生成支援 OpenAI 相容的 Audio Speech API。變更會在下一次開始或下一句語音時套用。"
        : "Speech recognition supports OpenAI gpt-live-transcribe and Groq Whisper (short chunk updates). Translation supports OpenAI or compatible Chat Completions services. Speech generation supports the OpenAI-compatible Audio Speech API. Changes apply on next Start or speech generation.";
    public string SaveNotice => UseChinese ? "設定會自動儲存。" : "Settings save automatically.";
    public string OutputLabel => UseChinese ? "音訊輸出" : "Audio output";
    public string RefreshOutputsLabel => UseChinese ? "重新整理" : "Refresh";
    public string OutputHelp => UseChinese
        ? "選擇播放 AI 語音的 Windows 音訊裝置。變更會套用至下一次播放；Windows 預設會跟隨系統目前的預設輸出。"
        : "Choose the Windows device for AI speech playback. Changes apply to the next playback; Windows default follows the system's current default output.";
    public string AudioOutputStatus => audioOutputError ??
        (audioOutputDeviceId is null
            ? (UseChinese ? "使用 Windows 預設輸出。" : "Using the Windows default output.")
            : SelectedAudioOutputDevice is { IsAvailable: false }
                ? (UseChinese ? "選定的輸出裝置目前無法使用。" : "The selected output device is unavailable.")
                : AudioOutputDevices.FirstOrDefault(device => device.Id == audioOutputDeviceId) is { } selected
                ? (UseChinese ? $"已選擇：{selected.Name}" : $"Selected: {selected.Name}")
                : (UseChinese ? "選定的輸出裝置目前無法使用。" : "The selected output device is unavailable."));
    public string EmptyNotice => !SttEnabled
        ? UseChinese ? "語音辨識 (STT) 未啟用。請在設定 → AI 選擇 STT 模型。" : "Speech recognition (STT) is not enabled. Select an STT model in Settings → AI."
        : audioSnapshot.State == AudioInputState.Capturing
        ? UseChinese ? "聆聽中，等待說話…" : "Listening; waiting for speech…"
        : UseChinese ? "選擇輸入並設定 AI 服務後按開始。" : "Choose an input, configure AI services, then Start.";

    partial void OnThemeChanged(ThemePreference value)
    {
        UpdateSettings();
    }

    partial void OnLanguageChanged(InterfaceLanguage value)
    {
        OnPropertyChanged(nameof(SaveTranscriptLabel));
        RefreshOptionLabels();
        RefreshAudioLabels();
        Providers.SetLanguage(UseChinese);

        foreach (string name in new[]
        {
            nameof(UseChinese), nameof(CurrentPageTitle), nameof(CurrentPageInformation), nameof(HomeLabel), nameof(LiveTitle), nameof(SettingsTitle), nameof(PreviewNotice),
            nameof(ReturnToLiveLabel), nameof(ClearTranscriptLabel), nameof(ClearTranscriptHint), nameof(StartLabel), nameof(PageInformationLabel),
            nameof(StopLabel),
            nameof(ThemeLabel), nameof(LanguageLabel), nameof(TextSizeLabel), nameof(VoiceLabel),
            nameof(StaleLabel), nameof(StorageLabel), nameof(ProviderNotice), nameof(SaveNotice), nameof(EmptyNotice),
            nameof(GeneralLabel), nameof(AiLabel), nameof(RetrySpeechLabel), nameof(OutputLabel),
            nameof(RefreshOutputsLabel), nameof(OutputHelp), nameof(AudioOutputStatus)
        })
        {
            OnPropertyChanged(name);
        }

        for (int index = 0; index < Segments.Count; index++)
        {
            TranscriptSegment segment = Segments[index];
            if (segment.SpeechOutputState != SpeechOutputState.NotRequested)
            {
                Segments[index] = segment with
                {
                    SpeechStatusLabel = SpeechLabel(segment.SpeechOutputState, segment.SpeechOutputFailure),
                    CanRetrySpeech = IsSpeechMode && segment.SpeechOutputState == SpeechOutputState.Failed
                };
            }
        }

        RetrySpeechCommand.NotifyCanExecuteChanged();
        RefreshServiceStatus();
        UpdateSettings();
    }

    private void RefreshOptionLabels()
    {
        ThemeOptions[0].Label = UseChinese ? "跟隨系統" : "System";
        ThemeOptions[1].Label = UseChinese ? "深色" : "Dark";
        ThemeOptions[2].Label = UseChinese ? "淺色" : "Light";
        LanguageOptions[0].Label = UseChinese ? "跟隨 Windows" : "Follow Windows";
        VoiceOptions[0].Label = UseChinese ? "男聲" : "Male";
        VoiceOptions[1].Label = UseChinese ? "女聲" : "Female";
    }

    partial void OnVoiceChanged(SpeechVoice value)
    {
        UpdateSettings();
    }

    partial void OnTranscriptFontSizeChanged(double value)
    {
        UpdateSettings();
    }

    partial void OnStaleAudioSecondsChanged(int value)
    {
        UpdateSettings();
    }

    partial void OnSelectedAudioOutputDeviceChanged(AudioOutputDevice? value)
    {
        if (!updatingOutputOptions && value is not null)
        {
            audioOutputDeviceId = value.Id;
            audioOutputError = null;
            OnPropertyChanged(nameof(AudioOutputStatus));
            UpdateSettings();
        }

        OnPropertyChanged(nameof(OutputDestinationDetails));
    }

    private void InitializeAudioOutputOptions()
    {
        AudioOutputDevice defaultDevice = AudioOutputDevices.FirstOrDefault(device => device.Id is null) ??
            new(null, "Windows default / Windows 預設");
        List<AudioOutputDevice> options = [defaultDevice];
        if (audioOutputDeviceId is not null)
        {
            options.Add(AudioOutputDevices.FirstOrDefault(device =>
                device.Id == audioOutputDeviceId && !device.IsAvailable) ??
                new(audioOutputDeviceId, "Selected device unavailable / 選定的裝置無法使用", IsAvailable: false));
        }

        updatingOutputOptions = true;
        try
        {
            AudioOutputDevices = options;
            SelectedAudioOutputDevice = options.FirstOrDefault(device => device.Id == audioOutputDeviceId);
        }
        finally
        {
            updatingOutputOptions = false;
        }
    }

    public Task LoadAudioOutputDevicesAsync() => RefreshAudioOutputsAsync();

    [RelayCommand]
    private async Task RefreshAudioOutputsAsync()
    {
        if (audioOutputDeviceProvider is null)
        {
            InitializeAudioOutputOptions();
            return;
        }

        try
        {
            IReadOnlyList<AudioOutputDevice> devices = await audioOutputDeviceProvider.GetDevicesAsync();
            AudioOutputDevice defaultDevice = AudioOutputDevices.FirstOrDefault(device => device.Id is null) ??
                new(null, "Windows default / Windows 預設");
            List<AudioOutputDevice> options = [defaultDevice];
            foreach (AudioOutputDevice device in devices.Where(device => device.Id is not null))
            {
                options.Add(AudioOutputDevices.FirstOrDefault(existing =>
                    existing.Id == device.Id && existing.IsAvailable && existing.Name == device.Name) ?? device);
            }

            if (audioOutputDeviceId is not null && options.All(device => device.Id != audioOutputDeviceId))
            {
                options.Add(AudioOutputDevices.FirstOrDefault(device =>
                    device.Id == audioOutputDeviceId && !device.IsAvailable) ??
                    new(audioOutputDeviceId, "Selected device unavailable / 選定的裝置無法使用", IsAvailable: false));
            }

            updatingOutputOptions = true;
            try
            {
                AudioOutputDevices = options;
                SelectedAudioOutputDevice = options.FirstOrDefault(device => device.Id == audioOutputDeviceId);
            }
            finally
            {
                updatingOutputOptions = false;
            }

            audioOutputError = null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
            InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            audioOutputError = (UseChinese ? "無法列出音訊輸出裝置：" : "Could not list audio output devices: ") +
                exception.Message;
        }

        OnPropertyChanged(nameof(AudioOutputStatus));
        OnPropertyChanged(nameof(OutputDestinationDetails));
    }

    private void UpdateSettings()
    {
        settings = settings with
        {
            Theme = Theme,
            Language = Language,
            Voice = Voice,
            AudioInputDeviceId = audioSnapshot.SelectedDeviceId,
            AudioOutputDeviceId = audioOutputDeviceId,
            TranscriptFontSize = TranscriptFontSize,
            StaleAudioSeconds = StaleAudioSeconds
        };
        savePending = true;
        _ = SavePendingSettingsAsync();
    }

    private async Task SavePendingSettingsAsync()
    {
        if (saveInProgress)
        {
            return;
        }

        saveInProgress = true;
        await saveGate.WaitAsync();

        try
        {
            while (savePending)
            {
                savePending = false;
                await settingsStore.SaveAsync(settings);
                SettingsStatus = string.Empty;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SettingsStatus = (UseChinese ? "無法儲存設定：" : "Could not save settings: ") + exception.Message;
        }
        finally
        {
            saveInProgress = false;
            saveGate.Release();
        }
    }

    public Task FlushSettingsAsync()
    {
        return WaitForSettingsAsync();
    }

    private async Task WaitForSettingsAsync()
    {
        await saveGate.WaitAsync();
        saveGate.Release();
    }

    [RelayCommand(CanExecute = nameof(CanLoadPreview))]
    private void LoadPreview()
    {
        Segments.Clear();
        Segments.Add(new(Guid.NewGuid(), 1, 1,
            "歡迎大家來到今天的主日禮拜。", "Welcome to today's Sunday worship service.", true));
        Segments.Add(new(Guid.NewGuid(), 2, 1,
            "今天我們一起思想如何在生活中彼此扶持。",
            "Today we reflect on how to support one another in our daily lives.", true,
            MandarinLowConfidence: true, EnglishLowConfidence: true));
        Segments.Add(new(Guid.NewGuid(), 3, 1,
            "讓我們一起禱告…", "Let us pray together…", false, IsCurrent: true));
    }

    private bool CanClearTranscript => CanLoadPreview && Segments.Count > 0;

    [RelayCommand(CanExecute = nameof(CanClearTranscript))]
    private void ClearTranscript()
    {
        if (liveSession is null)
        {
            CancelSpeechJobs();
            Segments.Clear();
        }
        else
        {
            liveSession.TryClearHistory();
        }
    }

    private sealed class UnavailableCredentialStore : IProviderCredentialStore
    {
        public Task<bool> HasKeyAsync(Guid providerId) => Task.FromResult(false);
        public Task<string?> ReadKeyAsync(Guid providerId) => Task.FromResult<string?>(null);
        public Task WriteKeyAsync(Guid providerId, string key) => Task.FromException(new IOException("Credential storage is not connected."));
        public Task DeleteKeyAsync(Guid providerId) => Task.FromException(new IOException("Credential storage is not connected."));
    }
}
