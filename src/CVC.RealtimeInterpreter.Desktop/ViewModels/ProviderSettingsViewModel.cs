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
        State = state;
        chinese = useChinese;
        Sections = ProviderCatalog.Roles.Select(role => new ServiceSectionViewModel(this, role)).ToArray();
        foreach (ServiceSectionViewModel section in Sections)
        {
            section.Sync(State);
        }
    }

    public ProviderConfiguration State
    {
        get; private set;
    }
    public IReadOnlyList<ServiceSectionViewModel> Sections
    {
        get;
    }

    [ObservableProperty]
    private string status = string.Empty;
    [ObservableProperty]
    private bool busy;

    public bool CanManage => !Busy && !shuttingDown;
    public string CheckSettingsLabel => chinese ? "測試設定" : "Test settings";
    public string CheckSettingsNotice => chinese
        ? "測試會連線所選的語音辨識服務，並傳送短句至翻譯服務；翻譯請求可能產生少量 API 費用。語音生成可在其區塊內另行試播。"
        : "Testing connects to the selected speech recognition model and sends a short text to translation; the translation request may incur a small API charge. Use the speech playback test in its section to check TTS.";
    public string TestAudioSttLabel => chinese ? "選音檔測試 STT" : "Test STT with audio file";
    public string TestAudioSttNotice => chinese
        ? "音檔會傳送至所選語音辨識服務。支援常見音訊格式，限 2 分鐘、30 MB；不會傳送至翻譯服務。可能產生 API 費用。"
        : "The audio file is sent to the selected speech recognition service. Common audio formats up to 2 minutes and 30 MB are supported. It is not sent to translation. API charges may apply.";
    public string TestSpeechLabel => chinese ? "試播語音生成" : "Test speech playback";
    public string TestSpeechNotice => chinese
        ? "會將一段測試英文傳送至所選語音生成服務，並透過所選輸出裝置播放。可能產生 API 費用。"
        : "A short English test phrase is sent to the selected speech generation model and played through the selected output. API charges may apply.";
    public string AddModelLabel => chinese ? "新增" : "Add";
    public string AddChoiceLabel => chinese ? "從內建清單新增模型" : "Add a model from the built-in list";
    public string CustomModelChoiceLabel => chinese ? "自訂模型 ID" : "custom model ID";
    public string EmptySectionLabel => chinese ? "尚未新增模型。" : "No models added yet.";
    public string UseLabel => chinese ? "啟用此模型（取消勾選即不啟用此功能）" : "Use this model (uncheck to leave this service off)";
    public string NameLabel => chinese ? "名稱" : "Name";
    public string ConnectionLabel => chinese ? "連線類型" : "Connection type";
    public string EndpointLabel => chinese ? "服務網址" : "Endpoint";
    public string ModelLabel => chinese ? "模型" : "Model";
    public string ModelIdLabel => chinese ? "模型 ID（OpenAI 相容格式可自行輸入）" : "Model ID (free text for OpenAI-compatible)";
    public string ApiKeyLabel => chinese ? "API 金鑰（自動安全儲存）" : "API key (saved securely automatically)";
    public string RemoveKeyLabel => chinese ? "移除金鑰" : "Remove key";
    public string DeleteLabel => chinese ? "刪除" : "Delete";
    public string CopyToSttLabel => chinese ? "複製到 STT" : "Copy to STT";
    public string CopyToTranslationLabel => chinese ? "複製到翻譯" : "Copy to Translation";
    public string CopyToSpeechLabel => chinese ? "複製到 TTS" : "Copy to TTS";
    public string CopyNotice => chinese
        ? "複製會連同服務網址與金鑰建立獨立的新項目。"
        : "Copying creates an independent entry with the same endpoint and key.";
    public string NoDefaultPromptLabel => chinese ? "（無預設內容，留白即不送出）" : "(No default; leave blank to send nothing)";
    public string TranscriptionPromptLabel => chinese ? "辨識提示（留白使用內建預設）" : "Transcription prompt (blank uses the built-in default)";
    public string TranslationPromptLabel => chinese ? "翻譯指示（留白使用內建預設）" : "Translation instructions (blank uses the built-in default)";
    public string SpeechPromptLabel => chinese ? "語音風格指示（選填）" : "Speech style instructions (optional)";
    public string GroqSttNotice => chinese
        ? "Groq 以短音訊分段更新，句子完成前會修正暫存文字。每次請求至少以 10 秒計費，暫存更新會增加用量；請確認帳戶速率限制。辨識提示請精簡（上限 224 tokens），建議使用中文詞彙。"
        : "Groq updates short audio chunks and revises partial text before finalizing. Each request is billed for at least 10 seconds; partial updates increase usage. Check your account's rate limits. Keep prompts brief (224-token limit), using Mandarin vocabulary.";

    public string RoleTitle(ProviderCapability role) => role switch
    {
        ProviderCapability.Stt => chinese ? "語音辨識 (STT)" : "Speech recognition (STT)",
        ProviderCapability.Translation => chinese ? "翻譯 (Translate)" : "Translation",
        _ => chinese ? "語音生成 (TTS)" : "Speech generation (TTS)"
    };

    public string RoleDescription(ProviderCapability role) => role switch
    {
        ProviderCapability.Stt => chinese
            ? "新增語音辨識模型並勾選要啟用的一個。沒有勾選，語音辨識即未啟用，無法開始。"
            : "Add speech recognition models and tick the one to use. With none ticked, speech recognition is off and Start is unavailable.",
        ProviderCapability.Translation => chinese
            ? "新增翻譯模型並勾選要啟用的一個。沒有勾選，則不翻譯；需先啟用 STT。"
            : "Add translation models and tick the one to use. With none ticked, nothing is translated; it needs STT enabled.",
        _ => chinese
            ? "新增語音生成模型並勾選要啟用的一個。沒有勾選，則不播放語音；需先啟用翻譯。"
            : "Add speech generation models and tick the one to use. With none ticked, no speech is played; it needs translation enabled."
    };

    public string ConnectionTypeLabel(ProviderConnectionType type) => type switch
    {
        ProviderConnectionType.OpenAi => "OpenAI",
        ProviderConnectionType.AzureSpeech => "Azure Speech",
        ProviderConnectionType.Groq => "Groq",
        _ => chinese ? "OpenAI 相容格式" : "OpenAI-compatible"
    };

    public string KeyStatusFor(Guid id) => storedKeys.Contains(id)
        ? chinese ? "此 Windows 使用者已儲存金鑰；輸入新值可取代。" : "Key stored for this Windows user; enter a value to replace it."
        : chinese ? "尚未儲存 API 金鑰。" : "No API key stored.";

    public bool HasKey(Guid id) => storedKeys.Contains(id);

    public bool CanCopy(ServiceModelViewModel source, ProviderCapability target) =>
        source.Role != target && ProviderCatalog.SupportedCapabilities(source.ConnectionType).HasFlag(target) &&
        (source.ConnectionType == ProviderConnectionType.OpenAiCompatible ||
            ProviderCatalog.ModelsFor(source.ConnectionType, target).Length > 0);

    public void SetLanguage(bool useChinese)
    {
        chinese = useChinese;
        foreach (string property in new[]
        {
            nameof(CheckSettingsLabel), nameof(CheckSettingsNotice), nameof(TestAudioSttLabel), nameof(TestAudioSttNotice),
            nameof(TestSpeechLabel), nameof(TestSpeechNotice), nameof(AddModelLabel), nameof(AddChoiceLabel),
            nameof(CustomModelChoiceLabel), nameof(EmptySectionLabel), nameof(UseLabel), nameof(NameLabel),
            nameof(ConnectionLabel), nameof(EndpointLabel), nameof(ModelLabel), nameof(ModelIdLabel), nameof(ApiKeyLabel),
            nameof(RemoveKeyLabel), nameof(DeleteLabel), nameof(CopyToSttLabel), nameof(CopyToTranslationLabel),
            nameof(CopyToSpeechLabel), nameof(CopyNotice), nameof(NoDefaultPromptLabel), nameof(TranscriptionPromptLabel),
            nameof(TranslationPromptLabel), nameof(SpeechPromptLabel), nameof(GroqSttNotice)
        })
        {
            OnPropertyChanged(property);
        }

        foreach (ServiceSectionViewModel section in Sections)
        {
            section.RefreshLabels();
        }
    }

    partial void OnBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanManage));
        CheckSettingsCommand.NotifyCanExecuteChanged();
        TestAudioSttCommand.NotifyCanExecuteChanged();
        TestSpeechCommand.NotifyCanExecuteChanged();
    }

    private bool Apply(ProviderConfiguration next)
    {
        try
        {
            next.Validate();
            State = next;
            save(next);
            Status = chinese ? "設定已變更，請重新測試。" : "Settings changed; test them again.";
            foreach (ServiceSectionViewModel section in Sections)
            {
                section.Sync(State);
            }

            return true;
        }
        catch (InvalidDataException exception)
        {
            Status = (chinese ? "無法套用：" : "Could not apply: ") + exception.Message;
            return false;
        }
    }

    private static ServiceSection Replace(ServiceSection section, Guid id, Func<ServiceModel, ServiceModel> update) =>
        section with
        {
            Models = section.Models.Select(model => model.Id == id ? update(model) : model).ToArray()
        };

    public void UpdateEntry(ProviderCapability role, Guid id, Func<ServiceModel, ServiceModel> update)
    {
        Apply(State.WithSection(role, Replace(State.SectionFor(role), id, update)));
    }

    public void SetActive(ProviderCapability role, Guid id)
    {
        Apply(State.WithSection(role, State.SectionFor(role) with
        {
            ActiveId = id
        }));
    }

    public void ClearActive(ProviderCapability role, Guid id)
    {
        ServiceSection section = State.SectionFor(role);
        if (section.ActiveId == id)
        {
            Apply(State.WithSection(role, section with
            {
                ActiveId = null
            }));
        }
    }

    public void AddEntry(ProviderCapability role, AddModelChoice choice)
    {
        ServiceModel entry = new(Guid.NewGuid(), ConnectionTypeLabel(choice.Type), choice.Type,
            ProviderCatalog.DefaultEndpoint(choice.Type), choice.ModelId ?? string.Empty);
        ServiceSection section = State.SectionFor(role);
        Apply(State.WithSection(role, section with
        {
            Models = [.. section.Models, entry],
            ActiveId = section.ActiveId ?? entry.Id
        }));
    }

    public async Task DeleteEntryAsync(ProviderCapability role, Guid id)
    {
        if (Busy)
        {
            return;
        }

        ServiceSection section = State.SectionFor(role);
        ProviderConfiguration next = State.WithSection(role, section with
        {
            Models = section.Models.Where(model => model.Id != id).ToArray(),
            ActiveId = section.ActiveId == id ? null : section.ActiveId
        });
        try
        {
            next.Validate();
            Busy = true;
            await FlushCredentialsAsync();
            await credentials.DeleteKeyAsync(id);
            storedKeys.Remove(id);
            Apply(next);
            if (section.ActiveId == id)
            {
                Status = chinese ? "已刪除使用中的模型；此服務目前未選擇模型。" : "The model in use was deleted; this service has no model selected.";
            }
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

    public async Task CopyEntryAsync(ProviderCapability role, Guid id, ProviderCapability target)
    {
        ServiceModel? source = State.SectionFor(role).Models.FirstOrDefault(model => model.Id == id);
        if (source is null || Busy)
        {
            return;
        }

        string? modelId = source.ConnectionType == ProviderConnectionType.OpenAiCompatible
            ? source.ModelId : ProviderCatalog.ModelsFor(source.ConnectionType, target).FirstOrDefault()?.Id;
        if (modelId is null)
        {
            Status = chinese ? "此連線類型沒有適用於該服務的內建模型。" : "This connection type has no built-in model for that service.";
            return;
        }

        ServiceModel copy = source with
        {
            Id = Guid.NewGuid(),
            ModelId = modelId,
            Prompt = null,
            KeySourceId = null
        };
        ServiceSection section = State.SectionFor(target);
        try
        {
            Busy = true;
            await FlushCredentialsAsync();
            string? key = await credentials.ReadKeyAsync(source.Id);
            if (!Apply(State.WithSection(target, section with
            {
                Models = [.. section.Models, copy],
                ActiveId = section.ActiveId ?? copy.Id
            })))
            {
                return;
            }

            if (!string.IsNullOrEmpty(key))
            {
                await credentials.WriteKeyAsync(copy.Id, key);
                storedKeys.Add(copy.Id);
                Sections.Single(item => item.Role == target).Entries.Single(item => item.Id == copy.Id).RefreshLabels();
            }

            Status = chinese ? "已複製為獨立的新項目；請確認模型後重新測試。" : "Copied as an independent entry; check the model and test again.";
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
            LiveAiFailure.MissingSelection => chinese ? "尚未選擇使用的模型，或尚未填寫服務網址。" : "No model is selected, or its endpoint is blank.",
            LiveAiFailure.MissingKey => chinese ? "尚未儲存此模型的 API 金鑰。" : "No API key is saved for this model.",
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

    public async Task InitializeCredentialsAsync()
    {
        try
        {
            foreach (ServiceModel entry in State.AllModels)
            {
                if (await credentials.HasKeyAsync(entry.Id))
                {
                    storedKeys.Add(entry.Id);
                }
            }

            await MigrateLegacyKeysAsync();
            foreach (ServiceSectionViewModel section in Sections)
            {
                section.RefreshLabels();
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status = exception.Message;
        }
    }

    // Settings saved before service-based models keyed credentials by provider connection; copy each key once.
    private async Task MigrateLegacyKeysAsync()
    {
        ServiceModel[] pending = State.AllModels.Where(entry => entry.KeySourceId is not null).ToArray();
        if (pending.Length == 0)
        {
            return;
        }

        foreach (ServiceModel entry in pending)
        {
            Guid source = entry.KeySourceId!.Value;
            if (!storedKeys.Contains(entry.Id) && await credentials.HasKeyAsync(source))
            {
                string? key = await credentials.ReadKeyAsync(source);
                if (!string.IsNullOrEmpty(key))
                {
                    await credentials.WriteKeyAsync(entry.Id, key);
                    storedKeys.Add(entry.Id);
                }
            }
        }

        ProviderConfiguration next = State;
        foreach (ProviderCapability role in ProviderCatalog.Roles)
        {
            next = next.WithSection(role, next.SectionFor(role) with
            {
                Models = next.SectionFor(role).Models.Select(model => model with { KeySourceId = null }).ToArray()
            });
        }

        State = next;
        save(next);
        foreach (Guid source in pending.Select(entry => entry.KeySourceId!.Value).Distinct())
        {
            await credentials.DeleteKeyAsync(source);
        }
    }

    public void QueueApiKey(Guid id, string key)
    {
        if (shuttingDown || string.IsNullOrEmpty(key) || State.AllModels.All(entry => entry.Id != id))
        {
            return;
        }

        Status = chinese ? "設定已變更，請重新測試。" : "Settings changed; test them again.";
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
                RefreshKeyStatus(id);
            }
            finally
            {
                keyGate.Release();
            }
        }
        catch (OperationCanceledException)
        {
            // A newer edit for the same entry replaces this draft.
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status = exception.Message;
        }
    }

    private void RefreshKeyStatus(Guid id)
    {
        foreach (ServiceModelViewModel entry in Sections.SelectMany(section => section.Entries).Where(item => item.Id == id))
        {
            entry.RefreshLabels();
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

    public async Task RemoveKeyAsync(Guid id)
    {
        try
        {
            Busy = true;
            await FlushCredentialsAsync();
            await credentials.DeleteKeyAsync(id);
            storedKeys.Remove(id);
            RefreshKeyStatus(id);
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
