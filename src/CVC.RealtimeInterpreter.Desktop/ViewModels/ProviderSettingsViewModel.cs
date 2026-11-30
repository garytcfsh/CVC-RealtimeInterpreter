using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CVC.RealtimeInterpreter.Core.Configuration;
using CVC.RealtimeInterpreter.Core.Providers;
using CVC.RealtimeInterpreter.Core.Transcripts;
using CVC.RealtimeInterpreter.Desktop.Services;

namespace CVC.RealtimeInterpreter.Desktop.ViewModels;

public partial class ProviderSettingsViewModel : ObservableObject
{
    private readonly IProviderCredentialStore credentials;
    private readonly Action<ProviderConfiguration> save;
    private readonly LiveAiSettingsChecker? settingsChecker;
    private readonly AudioFileSttTester? audioFileSttTester;
    private readonly SpeechOutputTester? speechOutputTester;
    private readonly Func<SpeechVoice> getVoice;
    private readonly Func<string?> getAudioOutputDeviceId;
    private readonly Dictionary<Guid, (CancellationTokenSource Cancellation, Task Task)> keyWrites = [];
    private readonly SemaphoreSlim keyGate = new(1, 1);
    private readonly HashSet<Guid> storedKeys = [];
    private readonly List<CancellationTokenSource> keyCancellations = [];
    private bool refreshing;
    private bool chinese;
    private bool shuttingDown;

    public ProviderSettingsViewModel(ProviderConfiguration state, IProviderCredentialStore credentials,
        Action<ProviderConfiguration> save, bool useChinese, LiveAiSettingsChecker? settingsChecker = null,
        AudioFileSttTester? audioFileSttTester = null, SpeechOutputTester? speechOutputTester = null,
        Func<SpeechVoice>? getVoice = null, Func<string?>? getAudioOutputDeviceId = null)
    {
        this.credentials = credentials;
        this.save = save;
        this.settingsChecker = settingsChecker;
        this.audioFileSttTester = audioFileSttTester;
        this.speechOutputTester = speechOutputTester;
        this.getVoice = getVoice ?? (() => SpeechVoice.Male);
        this.getAudioOutputDeviceId = getAudioOutputDeviceId ?? (() => null);
        State = IncludeNewBuiltInModels(state, out bool changed);
        chinese = useChinese;
        Assignments = ProviderCatalog.Roles.Select(role => new ServiceAssignmentViewModel(role, SetAssignment)).ToArray();
        if (changed)
        {
            save(State);
        }

        Refresh();
    }

    public ProviderConfiguration State
    {
        get; private set;
    }
    public IReadOnlyList<ServiceAssignmentViewModel> Assignments
    {
        get;
    }
    public IReadOnlyList<SettingOption<ProviderConnectionType>> ConnectionTypes
    {
        get;
    } =
    [
        new(ProviderConnectionType.OpenAi, "OpenAI"),
        new(ProviderConnectionType.AzureSpeech, "Azure Speech"),
        new(ProviderConnectionType.OpenAiCompatible, "OpenAI-compatible")
    ];

    [ObservableProperty]
    private IReadOnlyList<ProviderOption> profiles = [];
    [ObservableProperty]
    private ProviderOption? selectedProfile;
    [ObservableProperty]
    private string profileName = string.Empty;
    [ObservableProperty]
    private string endpoint = string.Empty;
    [ObservableProperty]
    private ProviderConnectionType connectionType;
    [ObservableProperty]
    private IReadOnlyList<ProviderModel> configuredModels = [];
    [ObservableProperty]
    private ProviderModel? selectedConfiguredModel;
    [ObservableProperty]
    private string newModelId = string.Empty;
    [ObservableProperty]
    private bool modelStt;
    [ObservableProperty]
    private bool modelTranslation;
    [ObservableProperty]
    private bool modelSpeech;
    [ObservableProperty]
    private bool modelStreaming = true;
    [ObservableProperty]
    private string status = string.Empty;
    [ObservableProperty]
    private bool busy;

    public bool HasSelectedProfile => SelectedProfile is not null;
    public bool CanManage => !Busy && !shuttingDown;
    public bool IsEditable => HasSelectedProfile && !Busy;
    public string Heading => chinese ? "供應商連線" : "Provider connections";
    public string AssignmentsHeading => chinese ? "服務指派" : "Service assignments";
    public string NameLabel => chinese ? "名稱" : "Name";
    public string EndpointLabel => chinese ? "服務網址" : "Endpoint";
    public string ConnectionLabel => chinese ? "連線類型" : "Connection type";
    public string ApiKeyLabel => chinese ? "API 金鑰（自動安全儲存）" : "API key (saved securely automatically)";
    public string KeyStatus => storedKeys.Contains(SelectedProfile?.Id ?? Guid.Empty)
        ? chinese ? "此 Windows 使用者已儲存金鑰；輸入新值可取代。" : "Key stored for this Windows user; enter a value to replace it."
        : chinese ? "尚未儲存 API 金鑰。" : "No API key stored.";
    public string AddLabel => chinese ? "新增供應商" : "Add provider";
    public string DeleteLabel => chinese ? "刪除供應商" : "Delete provider";
    public string RemoveKeyLabel => chinese ? "移除金鑰" : "Remove key";
    public string CheckSettingsLabel => chinese ? "測試設定" : "Test settings";
    public string CheckSettingsNotice => chinese
        ? "測試會連線語音辨識服務，並傳送短句至翻譯服務；翻譯請求可能產生少量 API 費用。語音生成可另行試播。"
        : "Testing connects to speech recognition and sends a short text to translation; the translation request may incur a small API charge. Use the separate speech playback test to check TTS.";
    public string TestAudioSttLabel => chinese ? "選音檔測試 STT" : "Test STT with audio file";
    public string TestAudioSttNotice => chinese
        ? "音檔會傳送至所選語音辨識服務。支援常見音訊格式，限 2 分鐘、30 MB；不會傳送至翻譯服務。可能產生 API 費用。"
        : "The audio file is sent to the selected speech recognition service. Common audio formats up to 2 minutes and 30 MB are supported. It is not sent to translation. API charges may apply.";
    public string TestSpeechLabel => chinese ? "試播語音生成" : "Test speech playback";
    public string TestSpeechNotice => chinese
        ? "會將一段測試英文傳送至所選語音生成服務，並透過 Windows 預設輸出播放。可能產生 API 費用。"
        : "A short English test phrase is sent to the assigned speech generation provider and played through the Windows default output. API charges may apply.";
    public string ModelsLabel => chinese ? "模型與能力" : "Models and capabilities";
    public string AddModelLabel => chinese ? "新增模型" : "Add model";
    public string RemoveModelLabel => chinese ? "移除模型" : "Remove model";
    public string ModelIdLabel => chinese ? "模型識別碼" : "Model ID";
    public string StreamingLabel => chinese ? "串流／即時結果" : "Streaming / live results";
    public string TranslationLabel => chinese ? "翻譯" : "Translation";
    public string SpeechLabel => chinese ? "語音生成" : "Speech generation";
    public string AssignmentHelp => chinese ? "為每個功能分別選擇供應商及模型。信心度不是必要條件。" : "Choose a provider and model for each function. Confidence scores are optional.";
    public string ModelHelp => chinese
        ? "自訂模型的能力由您宣告，尚未連線驗證。STT 模型必須支援即時結果。Azure 模型名稱代表服務預設系列。"
        : "Custom-model capabilities are user-declared and unverified. STT needs live results. Azure model IDs represent service-default families.";
    public string CapabilityTags => SelectedProfile?.Tags ?? string.Empty;

    private static ProviderConfiguration IncludeNewBuiltInModels(ProviderConfiguration configuration,
        out bool changed)
    {
        bool updated = false;
        ProviderProfile[] profiles = configuration.Profiles.Select(profile =>
        {
            if (!profile.IsBuiltIn)
            {
                return profile;
            }

            bool migrateSpeechModel = profile.ConnectionType == ProviderConnectionType.OpenAi &&
                profile.Models.Any(model => model.Id == "gpt-realtime-2.1-mini");
            ProviderModel[] models = profile.Models
                .Where(model => !migrateSpeechModel || model.Id != "gpt-realtime-2.1-mini")
                .ToArray();
            ProviderModel[] additions = ProviderCatalog.ModelsFor(profile.ConnectionType)
                .Where(known => models.All(existing => existing.Id != known.Id)).ToArray();
            if (!migrateSpeechModel && additions.Length == 0)
            {
                return profile;
            }

            updated = true;
            return profile with
            {
                Models = [.. models, .. additions]
            };
        }).ToArray();
        ServiceAssignment? speech = configuration.SpeechGeneration;
        if (speech is not null && speech.ModelId == "gpt-realtime-2.1-mini" &&
            profiles.Any(profile => profile.Id == speech.ProviderId && profile.IsBuiltIn &&
                profile.ConnectionType == ProviderConnectionType.OpenAi))
        {
            speech = speech with
            {
                ModelId = "gpt-4o-mini-tts"
            };
            updated = true;
        }

        changed = updated;
        return updated ? configuration with
        {
            Profiles = profiles,
            SpeechGeneration = speech
        } : configuration;
    }

    public void SetLanguage(bool useChinese)
    {
        chinese = useChinese;
        ConnectionTypes[2].Label = chinese ? "OpenAI 相容格式" : "OpenAI-compatible";
        foreach (string property in new[]
        {
            nameof(Heading), nameof(AssignmentsHeading), nameof(NameLabel), nameof(EndpointLabel), nameof(ConnectionLabel),
            nameof(ApiKeyLabel), nameof(KeyStatus), nameof(AddLabel), nameof(DeleteLabel), nameof(RemoveKeyLabel),
            nameof(CheckSettingsLabel), nameof(CheckSettingsNotice),
            nameof(TestAudioSttLabel), nameof(TestAudioSttNotice),
            nameof(TestSpeechLabel), nameof(TestSpeechNotice),
            nameof(ModelsLabel), nameof(AddModelLabel), nameof(RemoveModelLabel), nameof(ModelIdLabel), nameof(StreamingLabel),
            nameof(TranslationLabel), nameof(SpeechLabel), nameof(AssignmentHelp), nameof(ModelHelp)
        })
        {
            OnPropertyChanged(property);
        }

        foreach (ServiceAssignmentViewModel assignment in Assignments)
        {
            assignment.Refresh(State, chinese);
        }
    }

    private static string Tags(ProviderProfile profile) => string.Join(" · ", ProviderCatalog.Roles
        .Where(role => profile.Capabilities.HasFlag(role)).Select(role => role switch
        {
            ProviderCapability.Stt => "STT",
            ProviderCapability.Translation => "Translation",
            _ => "Speech generation"
        }));

    private void Refresh(Guid? select = null)
    {
        Guid? id = select ?? SelectedProfile?.Id;
        refreshing = true;
        try
        {
            Profiles = State.Profiles.Select(profile =>
                Profiles.FirstOrDefault(option => option.Id == profile.Id && option.Name == profile.Name && option.Tags == Tags(profile))
                ?? new ProviderOption(profile.Id, profile.Name, Tags(profile))).ToArray();
            SelectedProfile = Profiles.FirstOrDefault(profile => profile.Id == id) ?? Profiles.FirstOrDefault();
            LoadEditor();
        }
        finally
        {
            refreshing = false;
        }

        foreach (ServiceAssignmentViewModel assignment in Assignments)
        {
            assignment.Refresh(State, chinese);
        }

        SetLanguage(chinese);
    }

    private void LoadEditor()
    {
        ProviderProfile? profile = State.Profiles.FirstOrDefault(item => item.Id == SelectedProfile?.Id);
        ProfileName = profile?.Name ?? string.Empty;
        Endpoint = profile?.Endpoint ?? string.Empty;
        ConnectionType = profile?.ConnectionType ?? ProviderConnectionType.OpenAiCompatible;
        ConfiguredModels = profile?.Models ?? [];
        SelectedConfiguredModel = null;
        OnPropertyChanged(nameof(HasSelectedProfile));
        OnPropertyChanged(nameof(IsEditable));
        OnPropertyChanged(nameof(CapabilityTags));
        OnPropertyChanged(nameof(KeyStatus));
    }

    partial void OnSelectedProfileChanged(ProviderOption? value)
    {
        if (!refreshing && value is not null)
        {
            refreshing = true;
            LoadEditor();
            refreshing = false;
            Status = string.Empty;
        }
    }

    partial void OnBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(IsEditable));
        OnPropertyChanged(nameof(CanManage));
        CheckSettingsCommand.NotifyCanExecuteChanged();
        TestAudioSttCommand.NotifyCanExecuteChanged();
        TestSpeechCommand.NotifyCanExecuteChanged();
    }

    partial void OnProfileNameChanged(string value) => UpdateProfile();
    partial void OnEndpointChanged(string value) => UpdateProfile();
    partial void OnConnectionTypeChanged(ProviderConnectionType value) => UpdateProfile();

    private bool Apply(ProviderConfiguration next, Guid? select = null)
    {
        try
        {
            next.Validate();
            State = next;
            save(next);
            Status = chinese ? "設定已變更，請重新測試。" : "Settings changed; test them again.";
            Refresh(select);
            return true;
        }
        catch (InvalidDataException exception)
        {
            Status = (chinese ? "無法套用：" : "Could not apply: ") + exception.Message;
            return false;
        }
    }

    private void UpdateProfile()
    {
        if (refreshing || SelectedProfile is null)
        {
            return;
        }

        Guid id = SelectedProfile.Id;
        ProviderProfile current = State.Profiles.Single(profile => profile.Id == id);
        ProviderProfile updated = current with
        {
            Name = ProfileName,
            Endpoint = Endpoint,
            ConnectionType = ConnectionType,
            Models = current.ConnectionType == ConnectionType ? current.Models : ProviderCatalog.ModelsFor(ConnectionType)
        };
        Apply(State with
        {
            Profiles = State.Profiles.Select(profile => profile.Id == id ? updated : profile).ToArray()
        }, id);
    }

    private void SetAssignment(ProviderCapability role, ServiceAssignment? assignment)
    {
        Apply(State.WithAssignment(role, assignment));
    }

    [RelayCommand]
    private void AddProvider()
    {
        Guid id = Guid.NewGuid();
        ProviderProfile profile = new(id, chinese ? "新供應商" : "New provider", ProviderConnectionType.OpenAiCompatible, "", []);
        Apply(State with
        {
            Profiles = [.. State.Profiles, profile]
        }, id);
    }

    [RelayCommand]
    private async Task DeleteProviderAsync()
    {
        if (SelectedProfile is null || Busy)
        {
            return;
        }

        Guid id = SelectedProfile.Id;
        ProviderConfiguration next = State with
        {
            Profiles = State.Profiles.Where(profile => profile.Id != id).ToArray()
        };
        try
        {
            next.Validate();
            Busy = true;
            await FlushCredentialsAsync();
            await credentials.DeleteKeyAsync(id);
            storedKeys.Remove(id);
            Apply(next);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Status = exception.Message;
        }
        finally
        {
            Busy = false;
        }
    }

    private bool CanCheckSettings => !Busy && !shuttingDown && settingsChecker is not null;
    private bool CanTestAudioStt => !Busy && !shuttingDown && audioFileSttTester is not null;
    private bool CanTestSpeech => !Busy && !shuttingDown && speechOutputTester is not null;

    [RelayCommand(CanExecute = nameof(CanTestSpeech))]
    private async Task TestSpeechAsync()
    {
        if (speechOutputTester is null)
        {
            return;
        }

        Busy = true;
        Status = chinese ? "正在生成並播放測試語音…" : "Generating and playing the speech test…";
        try
        {
            await FlushCredentialsAsync();
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
            await speechOutputTester.TestAsync(State, getVoice(), getAudioOutputDeviceId(), timeout.Token);
            Status = chinese ? "語音生成及播放成功。" : "Speech generation and playback succeeded.";
        }
        catch (LiveAiException exception)
        {
            Status = GetCheckFailureMessage(exception);
        }
        catch (OperationCanceledException)
        {
            Status = chinese ? "語音測試逾時或已取消。" : "The speech test timed out or was canceled.";
        }
        catch (IOException)
        {
            Status = chinese
                ? "語音已生成，但無法播放。請檢查 Windows 音訊輸出裝置。"
                : "Speech was generated but could not be played. Check the Windows audio output device.";
        }
        finally
        {
            Busy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanCheckSettings))]
    private async Task CheckSettingsAsync()
    {
        if (settingsChecker is null)
        {
            return;
        }

        Busy = true;
        Status = chinese ? "正在測試語音辨識與翻譯設定…" : "Testing speech recognition and translation settings…";
        try
        {
            await FlushCredentialsAsync();
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
            await settingsChecker.CheckAsync(State, timeout.Token);
            Status = chinese
                ? "語音辨識與翻譯設定測試成功。語音生成未測試。"
                : "Speech recognition and translation settings passed. Speech generation was not tested.";
        }
        catch (LiveAiException exception)
        {
            Status = GetCheckFailureMessage(exception);
        }
        catch (OperationCanceledException)
        {
            Status = chinese
                ? "測試逾時。請檢查網路與服務網址，再重試。"
                : "The test timed out. Check the network and service endpoint, then try again.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status = chinese
                ? "無法讀取已儲存的 API 金鑰。請重新輸入金鑰後再測試。"
                : "The saved API key could not be read. Enter the key again and retest.";
        }
        finally
        {
            Busy = false;
        }
    }

    private string GetCheckFailureMessage(LiveAiException exception)
    {
        string service = exception.Role switch
        {
            ProviderCapability.Translation => chinese ? "翻譯" : "Translation",
            ProviderCapability.SpeechGeneration => chinese ? "語音生成" : "Speech generation",
            _ => chinese ? "語音辨識" : "Speech recognition"
        };
        string explanation = exception.Failure switch
        {
            LiveAiFailure.MissingSelection => chinese ? "尚未選擇供應商或模型。" : "No provider or model is selected.",
            LiveAiFailure.MissingKey => chinese ? "尚未儲存此供應商的 API 金鑰。" : "No API key is saved for this provider.",
            LiveAiFailure.UnsupportedProvider => chinese ? "目前尚未支援此供應商或模型。" : "This provider or model is not supported yet.",
            LiveAiFailure.Authentication => chinese ? "金鑰或帳戶權限無效。" : "The key or account access was rejected.",
            LiveAiFailure.QuotaExceeded => chinese ? "帳戶額度不足。" : "The account quota is exhausted.",
            LiveAiFailure.RateLimited => chinese ? "服務要求降低請求頻率，請稍後重試。" : "The service rate limit was reached; retry later.",
            LiveAiFailure.InvalidRequest => chinese ? "服務拒絕此設定。請檢查模型、服務網址及帳戶權限。" : "The service rejected this configuration. Check the model, endpoint, and account access.",
            _ => chinese ? "無法連線至服務。請檢查網路與服務網址。" : "The service could not be reached. Check the network and endpoint."
        };
        return chinese ? $"{service}設定測試失敗：{explanation}" : $"{service} settings test failed: {explanation}";
    }

    [RelayCommand(CanExecute = nameof(CanTestAudioStt))]
    private async Task TestAudioSttAsync(string filePath)
    {
        if (audioFileSttTester is null || string.IsNullOrWhiteSpace(filePath))
        {
            return;
        }

        Busy = true;
        Status = chinese ? "正在以即時語音辨識測試音檔…" : "Testing audio with live speech recognition…";
        try
        {
            await FlushCredentialsAsync();
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(90));
            string transcript = await audioFileSttTester.TranscribeAsync(State, filePath, timeout.Token);
            Status = (chinese ? "STT 測試成功：" : "STT test succeeded: ") + transcript;
        }
        catch (LiveAiException exception)
        {
            Status = GetCheckFailureMessage(exception);
        }
        catch (AudioFileSttException exception)
        {
            Status = exception.Failure switch
            {
                AudioFileSttFailure.MissingFile => chinese ? "找不到音檔，請重新選取。" : "Audio file not found. Select it again.",
                AudioFileSttFailure.FileTooLarge => chinese ? "音檔超過 30 MB 限制。" : "The audio file exceeds the 30 MB limit.",
                AudioFileSttFailure.DurationUnsupported => chinese ? "音檔長度必須大於 0 且不超過 2 分鐘。" : "Audio must be longer than zero and no more than 2 minutes.",
                AudioFileSttFailure.NoSpeech => chinese ? "服務未回傳辨識文字；請確認音檔含有清楚語音。" : "The service returned no transcript. Check that the file contains clear speech.",
                _ => chinese ? "無法解碼此音檔格式。" : "This audio format could not be decoded."
            };
        }
        catch (OperationCanceledException)
        {
            Status = chinese ? "音檔測試逾時，請稍後重試。" : "The audio test timed out. Try again later.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status = chinese ? "無法讀取此音檔。" : "The audio file could not be read.";
        }
        finally
        {
            Busy = false;
        }
    }

    [RelayCommand]
    private void AddModel()
    {
        if (SelectedProfile is null)
        {
            return;
        }

        ProviderCapability capabilities = (ModelStt ? ProviderCapability.Stt : ProviderCapability.None) |
            (ModelTranslation ? ProviderCapability.Translation : ProviderCapability.None) |
            (ModelSpeech ? ProviderCapability.SpeechGeneration : ProviderCapability.None);
        ProviderProfile profile = State.Profiles.Single(item => item.Id == SelectedProfile.Id);
        ProviderModel? known = ProviderCatalog.ModelsFor(profile.ConnectionType).FirstOrDefault(model => model.Id == NewModelId.Trim());
        ProviderModel model = known ?? new(NewModelId.Trim(), capabilities, ModelStreaming);
        ProviderProfile updated = profile with
        {
            Models = [.. profile.Models, model]
        };
        if (Apply(State with
        {
            Profiles = State.Profiles.Select(item => item.Id == profile.Id ? updated : item).ToArray()
        }))
        {
            NewModelId = string.Empty;
        }
    }

    [RelayCommand]
    private void RemoveModel()
    {
        if (SelectedProfile is null || SelectedConfiguredModel is null)
        {
            return;
        }

        ProviderProfile profile = State.Profiles.Single(item => item.Id == SelectedProfile.Id);
        ProviderProfile updated = profile with
        {
            Models = profile.Models.Where(model => model.Id != SelectedConfiguredModel.Id).ToArray()
        };
        Apply(State with
        {
            Profiles = State.Profiles.Select(item => item.Id == profile.Id ? updated : item).ToArray()
        });
    }

    public async Task InitializeCredentialsAsync()
    {
        try
        {
            foreach (ProviderProfile profile in State.Profiles)
            {
                if (await credentials.HasKeyAsync(profile.Id))
                {
                    storedKeys.Add(profile.Id);
                }
            }

            OnPropertyChanged(nameof(KeyStatus));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status = exception.Message;
        }
    }

    public void QueueApiKey(string key)
    {
        if (shuttingDown || SelectedProfile is null || string.IsNullOrEmpty(key))
        {
            return;
        }

        Status = chinese ? "設定已變更，請重新測試。" : "Settings changed; test them again.";
        Guid id = SelectedProfile.Id;
        if (keyWrites.TryGetValue(id, out var previous))
        {
            previous.Cancellation.Cancel();
        }

        CancellationTokenSource cancellation = new();
        keyCancellations.Add(cancellation);
        Task writing = WriteKeyAsync(id, key, cancellation.Token);
        keyWrites[id] = (cancellation, writing);
    }

    private async Task WriteKeyAsync(Guid id, string key, CancellationToken cancellation)
    {
        try
        {
            await Task.Delay(350, cancellation);
            await keyGate.WaitAsync(cancellation);
            try
            {
                await credentials.WriteKeyAsync(id, key);
                storedKeys.Add(id);
                Status = chinese ? "設定已變更，請重新測試。" : "Settings changed; test them again.";
                OnPropertyChanged(nameof(KeyStatus));
            }
            finally
            {
                keyGate.Release();
            }
        }
        catch (OperationCanceledException)
        {
            // A newer edit for the same provider replaces this draft.
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status = exception.Message;
        }
    }

    public async Task FlushCredentialsAsync()
    {
        await Task.WhenAll(keyWrites.Values.Select(item => item.Task).ToArray());
    }

    public async Task ShutdownAsync()
    {
        shuttingDown = true;
        await FlushCredentialsAsync();
        foreach (CancellationTokenSource cancellation in keyCancellations)
        {
            cancellation.Dispose();
        }
    }

    [RelayCommand]
    private async Task RemoveKeyAsync()
    {
        if (SelectedProfile is null)
        {
            return;
        }

        Guid id = SelectedProfile.Id;
        try
        {
            Busy = true;
            await FlushCredentialsAsync();
            await credentials.DeleteKeyAsync(id);
            storedKeys.Remove(id);
            OnPropertyChanged(nameof(KeyStatus));
            Status = string.Empty;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status = exception.Message;
        }
        finally
        {
            Busy = false;
        }
    }
}
