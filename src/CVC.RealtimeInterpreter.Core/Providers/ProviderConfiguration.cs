namespace CVC.RealtimeInterpreter.Core.Providers;

[Flags]
public enum ProviderCapability
{
    None = 0,
    Stt = 1,
    Translation = 2,
    SpeechGeneration = 4
}

public enum ProviderConnectionType
{
    OpenAi,
    AzureSpeech,
    OpenAiCompatible,
    Groq
}

public enum ProviderPromptKind
{
    None,
    Transcription,
    TranslationInstructions,
    SpeechInstructions
}

/// <summary>Catalog description of a model. <see cref="PromptKind"/> decides whether a prompt can be configured.</summary>
public sealed record ProviderModel(
    string Id,
    ProviderCapability Capabilities,
    bool Streaming = false,
    ProviderPromptKind PromptKind = ProviderPromptKind.None,
    string DefaultPrompt = "",
    bool ChunkedTranscription = false)
{
    public bool SupportsPrompt => PromptKind != ProviderPromptKind.None;
}

/// <summary>
/// One model the user configured for a single service. Exportable configuration; the API key lives in the
/// credential store under <see cref="Id"/>. <see cref="KeySourceId"/> only marks a key that must still be
/// copied from a pre-migration provider connection.
/// </summary>
public sealed record ServiceModel(
    Guid Id,
    string Name,
    ProviderConnectionType ConnectionType,
    string Endpoint,
    string ModelId,
    string? Prompt = null,
    Guid? KeySourceId = null);

public sealed record ServiceSection
{
    public ServiceModel[] Models { get; init; } = [];
    public Guid? ActiveId
    {
        get; init;
    }

    public ServiceModel? Active => ActiveId is null ? null : Models.FirstOrDefault(model => model.Id == ActiveId);
}

public sealed record ResolvedService(ServiceModel Entry, ProviderModel Model, string? Prompt);

public sealed record ProviderConfiguration
{
    public const int MaximumPromptLength = 4000;

    public ServiceSection Stt { get; init; } = new();
    public ServiceSection Translation { get; init; } = new();
    public ServiceSection SpeechGeneration { get; init; } = new();

    public ServiceSection SectionFor(ProviderCapability role) => role switch
    {
        ProviderCapability.Stt => Stt,
        ProviderCapability.Translation => Translation,
        ProviderCapability.SpeechGeneration => SpeechGeneration,
        _ => throw new ArgumentOutOfRangeException(nameof(role))
    };

    public ProviderConfiguration WithSection(ProviderCapability role, ServiceSection section) => role switch
    {
        ProviderCapability.Stt => this with { Stt = section },
        ProviderCapability.Translation => this with { Translation = section },
        ProviderCapability.SpeechGeneration => this with { SpeechGeneration = section },
        _ => throw new ArgumentOutOfRangeException(nameof(role))
    };

    public IEnumerable<ServiceModel> AllModels => ProviderCatalog.Roles.SelectMany(role => SectionFor(role).Models);

    public void Validate()
    {
        if (Stt is null || Translation is null || SpeechGeneration is null)
        {
            throw new InvalidDataException("Service sections are required.");
        }

        foreach (ProviderCapability role in ProviderCatalog.Roles)
        {
            ServiceSection section = SectionFor(role);
            if (section.Models is null || section.Models.Any(model => model is null))
            {
                throw new InvalidDataException("A service model entry is invalid.");
            }

            foreach (ServiceModel entry in section.Models)
            {
                ValidateEntry(entry, role);
            }

            if (section.ActiveId is not null && section.Models.All(model => model.Id != section.ActiveId))
            {
                throw new InvalidDataException("The selected model must be one of this service's models.");
            }
        }

        if (AllModels.Select(model => model.Id).Distinct().Count() != AllModels.Count())
        {
            throw new InvalidDataException("Model entry identifiers must be unique.");
        }
    }

    private static void ValidateEntry(ServiceModel entry, ProviderCapability role)
    {
        if (entry.Id == Guid.Empty || string.IsNullOrWhiteSpace(entry.Name) || entry.Name.Length > 100 ||
            !Enum.IsDefined(entry.ConnectionType) ||
            !ProviderCatalog.SupportedCapabilities(entry.ConnectionType).HasFlag(role))
        {
            throw new InvalidDataException("A model entry needs a name and a connection type that supports this service.");
        }

        // Blank endpoints are allowed while a new entry is being configured.
        if (entry.Endpoint is null || entry.Endpoint.Length > 2048 ||
            entry.Endpoint.Length > 0 && (!Uri.TryCreate(entry.Endpoint, UriKind.Absolute, out Uri? uri) ||
            !(uri.Scheme == "https" || uri.Scheme == "http" && uri.IsLoopback) ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)))
        {
            throw new InvalidDataException("Use an HTTPS endpoint (or local HTTP) without credentials, query parameters, or fragments.");
        }

        if (entry.ModelId is null || entry.ModelId.Length > 200)
        {
            throw new InvalidDataException("Choose a model for this service.");
        }

        ProviderModel? model = ProviderCatalog.Find(entry.ConnectionType, role, entry.ModelId);
        if (model is null && !(entry.ConnectionType == ProviderConnectionType.OpenAiCompatible &&
            entry.ModelId.Length == 0))
        {
            throw new InvalidDataException("Choose a built-in model that supports this service.");
        }

        if (!string.IsNullOrWhiteSpace(entry.Prompt) &&
            (model is null || !model.SupportsPrompt || entry.Prompt.Length > MaximumPromptLength))
        {
            throw new InvalidDataException("This model does not support a prompt, or the prompt is too long.");
        }
    }

    public ResolvedService Resolve(ProviderCapability role)
    {
        Validate();
        ServiceModel entry = SectionFor(role).Active ?? throw new InvalidDataException("Choose a model for this service.");
        ProviderModel model = ProviderCatalog.Find(entry.ConnectionType, role, entry.ModelId)
            ?? throw new InvalidDataException("Choose a model for this service.");
        if (string.IsNullOrWhiteSpace(entry.Endpoint))
        {
            throw new InvalidDataException("Set the selected model's endpoint.");
        }

        string? prompt = null;
        if (model.SupportsPrompt)
        {
            prompt = string.IsNullOrWhiteSpace(entry.Prompt) ? model.DefaultPrompt : entry.Prompt.Trim();
            if (prompt.Length == 0)
            {
                prompt = null;
            }
        }

        return new(entry, model, prompt);
    }
}
