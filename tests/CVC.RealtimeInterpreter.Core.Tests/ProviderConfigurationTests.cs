using System.Text.Json;
using CVC.RealtimeInterpreter.Core.Configuration;
using CVC.RealtimeInterpreter.Core.Providers;
using Xunit;

namespace CVC.RealtimeInterpreter.Core.Tests;

public sealed class ProviderConfigurationTests
{
    private static ServiceModel Entry(ProviderConnectionType type, string modelId,
        string? endpoint = null, string? prompt = null) =>
        new(Guid.NewGuid(), type.ToString(), type, endpoint ?? ProviderCatalog.DefaultEndpoint(type), modelId, prompt);

    private static ProviderConfiguration With(ProviderCapability role, params ServiceModel[] entries) =>
        new ProviderConfiguration().WithSection(role, new ServiceSection
        {
            Models = entries,
            ActiveId = entries.Length == 0 ? null : entries[0].Id
        });

    [Fact]
    public void Groq_catalog_supports_only_chunked_STT_with_independent_prompts_and_keys()
    {
        Assert.Equal(ProviderCapability.Stt, ProviderCatalog.SupportedCapabilities(ProviderConnectionType.Groq));
        Assert.Empty(ProviderCatalog.ModelsFor(ProviderConnectionType.Groq, ProviderCapability.Translation));
        Assert.Empty(ProviderCatalog.ModelsFor(ProviderConnectionType.Groq, ProviderCapability.SpeechGeneration));
        Assert.Equal(new[] { "whisper-large-v3-turbo", "whisper-large-v3" },
            ProviderCatalog.ModelsFor(ProviderConnectionType.Groq, ProviderCapability.Stt).Select(model => model.Id));
        Assert.All(ProviderCatalog.ModelsFor(ProviderConnectionType.Groq), model =>
        {
            Assert.False(model.Streaming);
            Assert.True(model.ChunkedTranscription);
            Assert.True(ProviderCatalog.Supports(model, ProviderCapability.Stt));
        });

        ServiceModel entry = Entry(ProviderConnectionType.Groq, "whisper-large-v3-turbo");
        ProviderConfiguration configuration = With(ProviderCapability.Stt, entry);
        configuration.Validate();
        Assert.Equal("https://api.groq.com/openai/v1", entry.Endpoint);
        Assert.Equal(ProviderCatalog.DefaultGroqTranscriptionPrompt, configuration.Resolve(ProviderCapability.Stt).Prompt);
        Assert.Throws<InvalidDataException>(() => With(ProviderCapability.Stt,
            Entry(ProviderConnectionType.Groq, "gpt-live-transcribe")).Validate());
        Assert.Throws<InvalidDataException>(() => With(ProviderCapability.Translation, entry).Validate());
    }

    [Fact]
    public void Defaults_are_empty_and_do_not_embed_credentials()
    {
        ProviderConfiguration state = ProviderCatalog.CreateDefaults();
        state.Validate();
        Assert.All(ProviderCatalog.Roles, role => Assert.Empty(state.SectionFor(role).Models));
        Assert.DoesNotContain("ApiKey", JsonSerializer.Serialize(state), StringComparison.OrdinalIgnoreCase);
        Assert.Throws<InvalidDataException>(() => state.Resolve(ProviderCapability.Stt));
    }

    [Fact]
    public void Resolves_each_service_from_its_own_active_model()
    {
        ServiceModel stt = Entry(ProviderConnectionType.AzureSpeech, "standard-realtime",
            "https://example.cognitiveservices.azure.com");
        ServiceModel translation = Entry(ProviderConnectionType.OpenAi, "gpt-4.1");
        ServiceModel secondTranslation = Entry(ProviderConnectionType.OpenAiCompatible, "local-model",
            "http://localhost:1234/v1");
        ServiceModel speech = Entry(ProviderConnectionType.OpenAi, "gpt-4o-mini-tts");
        ProviderConfiguration state = new ProviderConfiguration()
            .WithSection(ProviderCapability.Stt, new()
            {
                Models = [stt],
                ActiveId = stt.Id
            })
            .WithSection(ProviderCapability.Translation, new()
            {
                Models = [translation, secondTranslation],
                ActiveId = secondTranslation.Id
            })
            .WithSection(ProviderCapability.SpeechGeneration, new()
            {
                Models = [speech],
                ActiveId = speech.Id
            });

        Assert.Equal(stt.Id, state.Resolve(ProviderCapability.Stt).Entry.Id);
        Assert.Equal("local-model", state.Resolve(ProviderCapability.Translation).Model.Id);
        Assert.Equal("gpt-4o-mini-tts", state.Resolve(ProviderCapability.SpeechGeneration).Model.Id);
        Assert.Null(state.WithSection(ProviderCapability.Stt, new()).Stt.Active);
        Assert.NotNull(state.WithSection(ProviderCapability.Stt, new()).Translation.Active);
    }

    [Fact]
    public void Uses_catalog_default_prompts_until_the_user_overrides_them()
    {
        ProviderConfiguration state = With(ProviderCapability.Translation,
            Entry(ProviderConnectionType.OpenAi, "gpt-4.1"));
        Assert.Equal(ProviderCatalog.DefaultTranslationPrompt, state.Resolve(ProviderCapability.Translation).Prompt);

        ServiceModel custom = Entry(ProviderConnectionType.OpenAi, "gpt-4.1", prompt: "  Use formal English.  ");
        state = With(ProviderCapability.Translation, custom);
        Assert.Equal("Use formal English.", state.Resolve(ProviderCapability.Translation).Prompt);

        state = With(ProviderCapability.Stt, Entry(ProviderConnectionType.OpenAi, "gpt-live-transcribe"));
        Assert.Equal(ProviderCatalog.DefaultTranscriptionPrompt, state.Resolve(ProviderCapability.Stt).Prompt);

        state = With(ProviderCapability.SpeechGeneration, Entry(ProviderConnectionType.OpenAi, "gpt-4o-mini-tts"));
        Assert.Null(state.Resolve(ProviderCapability.SpeechGeneration).Prompt);
    }

    [Fact]
    public void Only_models_that_support_prompts_accept_one()
    {
        Assert.Throws<InvalidDataException>(() => With(ProviderCapability.Stt,
            Entry(ProviderConnectionType.AzureSpeech, "standard-realtime", "https://example.test", "Prompt")).Validate());
        Assert.Throws<InvalidDataException>(() => With(ProviderCapability.Translation,
            Entry(ProviderConnectionType.OpenAi, "gpt-4.1", prompt: new string('x', ProviderConfiguration.MaximumPromptLength + 1))).Validate());
        With(ProviderCapability.SpeechGeneration,
            Entry(ProviderConnectionType.OpenAi, "gpt-4o-mini-tts", prompt: "Speak warmly.")).Validate();
        With(ProviderCapability.Translation,
            Entry(ProviderConnectionType.OpenAiCompatible, "any-chat-model", "https://example.test/v1", "Prompt")).Validate();
        Assert.Throws<InvalidDataException>(() => With(ProviderCapability.SpeechGeneration,
            Entry(ProviderConnectionType.OpenAiCompatible, "any-tts-model", "https://example.test/v1", "Prompt")).Validate());
    }

    [Theory]
    [InlineData("http://remote.example.com")]
    [InlineData("******example.com")]
    [InlineData("https://example.com?api_key=secret")]
    [InlineData("https://example.com#secret")]
    [InlineData("file:///C:/data")]
    public void Rejects_invalid_or_secret_bearing_endpoints(string endpoint)
    {
        ProviderConfiguration state = With(ProviderCapability.Stt,
            Entry(ProviderConnectionType.OpenAi, "gpt-live-transcribe", endpoint));
        Assert.Throws<InvalidDataException>(state.Validate);
    }

    [Fact]
    public void Allows_incomplete_entries_without_claiming_readiness()
    {
        ServiceModel entry = Entry(ProviderConnectionType.OpenAi, "gpt-live-transcribe", "");
        ProviderConfiguration state = With(ProviderCapability.Stt, entry);
        state.Validate();
        Assert.Throws<InvalidDataException>(() => state.Resolve(ProviderCapability.Stt));
        state = With(ProviderCapability.Stt, entry with
        {
            Endpoint = "http://localhost:1234/v1"
        });
        Assert.NotNull(state.Resolve(ProviderCapability.Stt).Model);

        ServiceModel compatible = Entry(ProviderConnectionType.OpenAiCompatible, "", "https://example.test/v1");
        state = With(ProviderCapability.Translation, compatible);
        state.Validate();
        Assert.Throws<InvalidDataException>(() => state.Resolve(ProviderCapability.Translation));
    }

    [Fact]
    public void Rejects_models_outside_the_catalog_or_in_the_wrong_service()
    {
        Assert.Throws<InvalidDataException>(() => With(ProviderCapability.Stt,
            Entry(ProviderConnectionType.OpenAi, "gpt-4.1")).Validate());
        Assert.Throws<InvalidDataException>(() => With(ProviderCapability.Translation,
            Entry(ProviderConnectionType.OpenAi, "my-own-model")).Validate());
        Assert.Throws<InvalidDataException>(() => With(ProviderCapability.Translation,
            Entry(ProviderConnectionType.AzureSpeech, "standard-realtime", "https://example.test")).Validate());
        Assert.Throws<InvalidDataException>(() => With(ProviderCapability.SpeechGeneration,
            Entry(ProviderConnectionType.OpenAi, "")).Validate());
        With(ProviderCapability.Translation,
            Entry(ProviderConnectionType.OpenAiCompatible, "my-own-model", "https://example.test/v1")).Validate();
    }

    [Fact]
    public void Rejects_duplicate_identifiers_and_dangling_active_models()
    {
        ServiceModel entry = Entry(ProviderConnectionType.OpenAi, "gpt-live-transcribe");
        Assert.Throws<InvalidDataException>(() => With(ProviderCapability.Stt, entry, entry).Validate());
        Assert.Throws<InvalidDataException>(() => new ProviderConfiguration
        {
            Stt = new() { Models = [entry], ActiveId = entry.Id },
            Translation = new() { Models = [Entry(ProviderConnectionType.OpenAi, "gpt-4.1") with { Id = entry.Id }] }
        }.Validate());
        Assert.Throws<InvalidDataException>(() => new ProviderConfiguration
        {
            Stt = new() { Models = [entry], ActiveId = Guid.NewGuid() }
        }.Validate());
        new ProviderConfiguration { Stt = new() { Models = [entry] } }.Validate();
    }

    [Fact]
    public async Task Persists_service_models_through_the_settings_store()
    {
        string directory = Path.Combine(Path.GetTempPath(), "CVC-Providers-" + Guid.NewGuid().ToString("N"));
        try
        {
            ProviderConfiguration providers = With(ProviderCapability.Translation,
                Entry(ProviderConnectionType.OpenAi, "gpt-4.1", prompt: "Formal English."));
            JsonSettingsStore store = new(Path.Combine(directory, "settings.json"));
            await store.SaveAsync(new AppSettings { Providers = providers });
            AppSettings reloaded = await store.LoadAsync();

            Assert.Equivalent(providers, reloaded.Providers, strict: true);
            Assert.Equal(providers.Translation.ActiveId, reloaded.Providers!.Translation.ActiveId);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Fact]
    public async Task Migrates_schema_1_connections_into_service_model_lists_with_key_sources()
    {
        string directory = Path.Combine(Path.GetTempPath(), "CVC-Providers-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(directory);
            Guid openAi = Guid.NewGuid();
            Guid custom = Guid.NewGuid();
            string json = $$"""
                {"SchemaVersion":1,"Theme":"Dark","Providers":{"Profiles":[
                {"Id":"{{openAi}}","Name":"OpenAI","ConnectionType":"OpenAi","Endpoint":"https://api.openai.com/v1","IsBuiltIn":true,
                 "Models":[{"Id":"gpt-live-transcribe","Capabilities":"Stt","Streaming":true},
                           {"Id":"gpt-4.1","Capabilities":"Translation","Streaming":true},
                           {"Id":"gpt-4o-mini-tts","Capabilities":"SpeechGeneration","Streaming":false}]},
                {"Id":"{{custom}}","Name":"Local","ConnectionType":"OpenAiCompatible","Endpoint":"http://localhost:1234/v1","IsBuiltIn":false,
                 "Models":[{"Id":"local-chat","Capabilities":"Translation","Streaming":false},
                           {"Id":"local-stt","Capabilities":"Stt, SpeechGeneration","Streaming":true}]}],
                "Stt":{"ProviderId":"{{openAi}}","ModelId":"gpt-live-transcribe"},
                "Translation":{"ProviderId":"{{custom}}","ModelId":"local-chat"},
                "SpeechGeneration":null
                }
                }
                """;
            string path = Path.Combine(directory, "settings.json");
            await File.WriteAllTextAsync(path, json);

            AppSettings settings = await new JsonSettingsStore(path).LoadAsync();

            Assert.Equal(2, settings.SchemaVersion);
            Assert.Equal(ThemePreference.Dark, settings.Theme);
            ProviderConfiguration providers = settings.Providers!;
            ServiceModel stt = Assert.Single(providers.Stt.Models, model => model.ModelId == "gpt-live-transcribe");
            Assert.Equal(stt.Id, providers.Stt.ActiveId);
            Assert.Equal(openAi, stt.KeySourceId);
            Assert.Equal("local-stt", Assert.Single(providers.Stt.Models, model => model.ModelId == "local-stt").ModelId);
            Assert.Equal(["local-chat"], providers.Translation.Models.Select(model => model.ModelId));
            Assert.Equal("local-chat", providers.Translation.Active!.ModelId);
            Assert.Equal(custom, providers.Translation.Active.KeySourceId);
            Assert.Equal(["local-stt"], providers.SpeechGeneration.Models.Select(model => model.ModelId));
            Assert.Null(providers.SpeechGeneration.ActiveId);
            Assert.Equal(providers.AllModels.Count(), providers.AllModels.Select(model => model.Id).Distinct().Count());
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }
}
