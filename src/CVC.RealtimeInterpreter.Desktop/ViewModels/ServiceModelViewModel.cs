using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CVC.RealtimeInterpreter.Core.Providers;

namespace CVC.RealtimeInterpreter.Desktop.ViewModels;

/// <summary>Editable card for one model configured inside a service section.</summary>
public sealed partial class ServiceModelViewModel : ObservableObject
{
    private readonly ProviderSettingsViewModel owner;
    private bool syncing;

    public ServiceModelViewModel(ProviderSettingsViewModel owner, ProviderCapability role, ServiceModel entry)
    {
        this.owner = owner;
        Role = role;
        Id = entry.Id;
        ConnectionType = entry.ConnectionType;
        ModelChoices = ProviderCatalog.ModelsFor(entry.ConnectionType, role).Select(model => model.Id).ToArray();
        Sync(entry, false);
    }

    public Guid Id
    {
        get;
    }
    public ProviderCapability Role
    {
        get;
    }
    public ProviderConnectionType ConnectionType
    {
        get;
    }
    public IReadOnlyList<string> ModelChoices
    {
        get;
    }
    public ProviderSettingsViewModel Owner => owner;
    public bool IsCustomModel => ConnectionType == ProviderConnectionType.OpenAiCompatible;
    public bool IsCatalogModel => !IsCustomModel;
    public ProviderModel? Model => ProviderCatalog.Find(ConnectionType, Role, ModelId);
    public bool SupportsPrompt => Model?.SupportsPrompt == true;
    public string PromptPlaceholder => string.IsNullOrEmpty(Model?.DefaultPrompt)
        ? owner.NoDefaultPromptLabel : Model!.DefaultPrompt;
    public string PromptLabel => Model?.PromptKind switch
    {
        ProviderPromptKind.Transcription => owner.TranscriptionPromptLabel,
        ProviderPromptKind.TranslationInstructions => owner.TranslationPromptLabel,
        _ => owner.SpeechPromptLabel
    };
    public string ConnectionLabelText => owner.ConnectionTypeLabel(ConnectionType);
    public bool HasProcessingNotice => ConnectionType == ProviderConnectionType.Groq;
    public string ProcessingNotice => HasProcessingNotice ? owner.GroqSttNotice : string.Empty;
    public bool HasKey => owner.HasKey(Id);
    public string KeyStatus => owner.KeyStatusFor(Id);
    public bool CanCopyToStt => owner.CanCopy(this, ProviderCapability.Stt);
    public bool CanCopyToTranslation => owner.CanCopy(this, ProviderCapability.Translation);
    public bool CanCopyToSpeech => owner.CanCopy(this, ProviderCapability.SpeechGeneration);

    [ObservableProperty]
    private string name = string.Empty;
    [ObservableProperty]
    private string endpoint = string.Empty;
    [ObservableProperty]
    private string modelId = string.Empty;
    [ObservableProperty]
    private string prompt = string.Empty;
    [ObservableProperty]
    private bool isActive;

    public void Sync(ServiceModel entry, bool active)
    {
        syncing = true;
        try
        {
            Name = entry.Name;
            Endpoint = entry.Endpoint;
            ModelId = entry.ModelId;
            Prompt = entry.Prompt ?? string.Empty;
            IsActive = active;
        }
        finally
        {
            syncing = false;
        }

        RefreshLabels();
    }

    public void RefreshLabels()
    {
        foreach (string property in new[]
        {
            nameof(PromptPlaceholder), nameof(PromptLabel), nameof(ConnectionLabelText), nameof(HasKey), nameof(KeyStatus),
            nameof(CanCopyToStt), nameof(CanCopyToTranslation), nameof(CanCopyToSpeech), nameof(SupportsPrompt), nameof(ProcessingNotice)
        })
        {
            OnPropertyChanged(property);
        }
    }

    partial void OnNameChanged(string value) => Push();
    partial void OnEndpointChanged(string value) => Push();
    partial void OnPromptChanged(string value) => Push();

    partial void OnModelIdChanged(string value)
    {
        if (!syncing && !SupportsPrompt && Prompt.Length > 0)
        {
            syncing = true;
            Prompt = string.Empty;
            syncing = false;
        }

        Push();
        RefreshLabels();
    }

    partial void OnIsActiveChanged(bool value)
    {
        if (syncing)
        {
            return;
        }

        if (value)
        {
            owner.SetActive(Role, Id);
        }
        else
        {
            owner.ClearActive(Role, Id);
        }
    }

    private void Push()
    {
        if (syncing)
        {
            return;
        }

        owner.UpdateEntry(Role, Id, entry => entry with
        {
            Name = Name,
            Endpoint = Endpoint,
            ModelId = ModelId,
            Prompt = string.IsNullOrWhiteSpace(Prompt) ? null : Prompt
        });
    }

    [RelayCommand]
    private Task DeleteAsync() => owner.DeleteEntryAsync(Role, Id);

    [RelayCommand]
    private Task RemoveKeyAsync() => owner.RemoveKeyAsync(Id);

    [RelayCommand]
    private Task CopyToSttAsync() => owner.CopyEntryAsync(Role, Id, ProviderCapability.Stt);

    [RelayCommand]
    private Task CopyToTranslationAsync() => owner.CopyEntryAsync(Role, Id, ProviderCapability.Translation);

    [RelayCommand]
    private Task CopyToSpeechAsync() => owner.CopyEntryAsync(Role, Id, ProviderCapability.SpeechGeneration);
}
