using System.Buffers.Binary;
using System.Net;
using System.Text;
using CVC.RealtimeInterpreter.Core.Providers;
using CVC.RealtimeInterpreter.Core.Providers.Groq;
using CVC.RealtimeInterpreter.Core.Configuration;
using Xunit;

namespace CVC.RealtimeInterpreter.Core.Tests;

public sealed class GroqProcessingTests
{
    [Fact]
    public async Task Settings_round_trip_preserves_the_selected_Groq_model_endpoint_and_prompt()
    {
        string path = Path.GetTempFileName();
        try
        {
            JsonSettingsStore store = new(path);
            ProviderConfiguration configuration = Configuration();
            ServiceModel entry = configuration.Stt.Models[0] with
            {
                Prompt = "主日禮拜、耶穌。"
            };
            configuration = configuration with
            {
                Stt = configuration.Stt with
                {
                    Models = [entry]
                }
            };
            await store.SaveAsync(new()
            {
                Providers = configuration
            });
            AppSettings loaded = await store.LoadAsync();
            Assert.Equal(configuration.Stt.ActiveId, loaded.Providers!.Stt.ActiveId);
            Assert.Equal(entry, loaded.Providers.Resolve(ProviderCapability.Stt).Entry);
            Assert.Contains("Groq", await File.ReadAllTextAsync(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("whisper-large-v3-turbo")]
    [InlineData("whisper-large-v3")]
    public async Task Uploads_bounded_PCM_as_WAV_with_Mandarin_language_and_configured_context(string model)
    {
        RecordingHttp handler = new(HttpStatusCode.OK, """{"text":" 歡迎 Jesus。 "}""");
        using HttpClient http = new(handler);
        GroqTranscriptionClient client = new(http, new("https://api.groq.com/openai/v1"), "synthetic-secret", model, "主日禮拜、耶穌。");
        byte[] pcm = new byte[4800];
        pcm[0] = 25;
        string result = await client.TranscribeAsync(pcm, CancellationToken.None);
        Assert.Equal("歡迎 Jesus。", result);
        Assert.Equal(HttpMethod.Post, handler.Method);
        Assert.Equal("https://api.groq.com/openai/v1/audio/transcriptions", handler.Endpoint!.AbsoluteUri);
        Assert.Equal("Bearer synthetic-secret", handler.Authorization);
        Assert.Equal(model, handler.Fields["model"]);
        Assert.Equal("zh", handler.Fields["language"]);
        Assert.Equal("json", handler.Fields["response_format"]);
        Assert.Equal("主日禮拜、耶穌。", handler.Fields["prompt"]);
        byte[] wave = handler.File!;
        Assert.Equal(pcm.Length + 44, wave.Length);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wave.AsSpan(0, 4)));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(wave.AsSpan(8, 4)));
        Assert.Equal(24000, BinaryPrimitives.ReadInt32LittleEndian(wave.AsSpan(24)));
        Assert.Equal(1, BinaryPrimitives.ReadInt16LittleEndian(wave.AsSpan(22)));
        Assert.Equal(16, BinaryPrimitives.ReadInt16LittleEndian(wave.AsSpan(34)));
        Assert.Equal(pcm.Length, BinaryPrimitives.ReadInt32LittleEndian(wave.AsSpan(40)));
        Assert.Equal(pcm, wave[44..]);
        Assert.Equal("audio/wav", handler.FileType);
        Assert.DoesNotContain(handler.Fields.Values, value => value.Contains("synthetic-secret", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Connection_probe_checks_model_access_without_uploading_audio_or_using_WebSockets()
    {
        RecordingHttp handler = new(HttpStatusCode.OK, """{"id":"whisper-large-v3-turbo"}""");
        using HttpClient http = new(handler);
        Keys keys = new();
        ProviderConfiguration configuration = Configuration();
        LiveAiServiceFactory factory = new(keys, http, () => throw new InvalidOperationException("Groq must not open a WebSocket."));
        PreparedLiveAiServices prepared = await factory.PrepareAsync(configuration, CancellationToken.None);
        Assert.Null(prepared.Translation);
        Assert.Equal(0, handler.Calls);
        Assert.Equal(configuration.Stt.ActiveId, Assert.Single(keys.Reads));
        await using ILiveTranscriptionConnection connection = prepared.CreateTranscription();
        await connection.ConnectAsync(CancellationToken.None);
        Assert.Equal(HttpMethod.Get, handler.Method);
        Assert.Equal("https://api.groq.com/openai/v1/models/whisper-large-v3-turbo", handler.Endpoint!.AbsoluteUri);
        Assert.Null(handler.File);
        Assert.Empty(handler.Fields);
    }

    [Fact]
    public async Task Missing_Groq_key_blocks_preparation_before_network_use()
    {
        RecordingHttp handler = new(HttpStatusCode.OK, "{}");
        using HttpClient http = new(handler);
        LiveAiServiceFactory factory = new(new Keys { Missing = true }, http);
        LiveAiException error = await Assert.ThrowsAsync<LiveAiException>(() => factory.PrepareAsync(Configuration(), CancellationToken.None));
        Assert.Equal(LiveAiFailure.MissingKey, error.Failure);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Groq_STT_and_OpenAI_translation_use_independent_entry_keys_and_selected_prompts()
    {
        RecordingHttp handler = new(HttpStatusCode.OK, """{"choices":[{"message":{"content":"Welcome."}}]}""");
        using HttpClient http = new(handler);
        Keys keys = new();
        ProviderConfiguration configuration = Configuration();
        ServiceModel translation = new(Guid.NewGuid(), "English", ProviderConnectionType.OpenAi,
            "https://api.openai.com/v1", "gpt-4.1", "Use American English.");
        configuration = configuration with
        {
            Translation = new()
            {
                Models = [translation],
                ActiveId = translation.Id
            }
        };
        PreparedLiveAiServices services = await new LiveAiServiceFactory(keys, http).PrepareAsync(configuration, CancellationToken.None);
        Assert.NotNull(services.Translation);
        await services.Translation.TranslateAsync(new(Guid.NewGuid(), 1, "歡迎。", true, null));
        Assert.Equal("Bearer key-" + translation.Id, handler.Authorization);
        Assert.Equal("https://api.openai.com/v1/chat/completions", handler.Endpoint!.AbsoluteUri);
        Assert.Equal(new[] { configuration.Stt.ActiveId!.Value, translation.Id }, keys.Reads);
    }

    [Theory]
    [InlineData(401, "private synthetic-secret response", LiveAiFailure.Authentication)]
    [InlineData(403, "{}", LiveAiFailure.Authentication)]
    [InlineData(402, "{}", LiveAiFailure.QuotaExceeded)]
    [InlineData(429, "{\"error\":{\"code\":\"insufficient_quota\",\"message\":\"synthetic-secret\"}}", LiveAiFailure.QuotaExceeded)]
    [InlineData(429, "{\"error\":{\"code\":\"rate_limit_exceeded\",\"message\":\"synthetic-secret\"}}", LiveAiFailure.RateLimited)]
    [InlineData(400, "[]", LiveAiFailure.InvalidRequest)]
    [InlineData(500, "temporarily unavailable", LiveAiFailure.Network)]
    public async Task Errors_preserve_safe_failure_codes_without_provider_bodies_or_keys(int status, string body, LiveAiFailure expected)
    {
        using HttpClient http = new(new RecordingHttp((HttpStatusCode)status, body));
        GroqTranscriptionClient client = new(http, new("https://api.groq.com/openai/v1/"), "synthetic-secret", "whisper-large-v3");
        LiveAiException error = await Assert.ThrowsAsync<LiveAiException>(() => client.TranscribeAsync(new byte[4800], CancellationToken.None));
        Assert.Equal(expected, error.Failure);
        Assert.Equal(ProviderCapability.Stt, error.Role);
        Assert.DoesNotContain("synthetic-secret", error.ToString());
    }

    [Theory]
    [InlineData("{\"text\":42}")]
    [InlineData("{\"choices\":[]}")]
    [InlineData("[]")]
    [InlineData("invalid json")]
    public async Task Malformed_success_response_fails_safely(string body)
    {
        using HttpClient http = new(new RecordingHttp(HttpStatusCode.OK, body));
        GroqTranscriptionClient client = new(http, new("https://api.groq.com/openai/v1/"), "secret", "whisper-large-v3");
        LiveAiException error = await Assert.ThrowsAsync<LiveAiException>(() => client.TranscribeAsync(new byte[4800], CancellationToken.None));
        Assert.Equal(LiveAiFailure.InvalidRequest, error.Failure);
    }

    [Fact]
    public async Task Empty_transcript_is_allowed_and_oversized_response_is_rejected()
    {
        using HttpClient empty = new(new RecordingHttp(HttpStatusCode.OK, """{"text":""}"""));
        GroqTranscriptionClient client = new(empty, new("https://api.groq.com/openai/v1/"), "key", "whisper-large-v3");
        Assert.Empty(await client.TranscribeAsync(new byte[4800], CancellationToken.None));
        using HttpClient large = new(new RecordingHttp(HttpStatusCode.OK, new string('x', 256 * 1024 + 1)));
        client = new(large, new("https://api.groq.com/openai/v1/"), "key", "whisper-large-v3");
        await Assert.ThrowsAsync<LiveAiException>(() => client.TranscribeAsync(new byte[4800], CancellationToken.None));
    }

    [Fact]
    public async Task Cancellation_stops_the_in_flight_upload_without_becoming_a_network_error()
    {
        using HttpClient http = new(new BlockingHttp());
        GroqTranscriptionClient client = new(http, new("https://api.groq.com/openai/v1/"), "key", "whisper-large-v3");
        using CancellationTokenSource cancellation = new();
        Task<string> request = client.TranscribeAsync(new byte[4800], cancellation.Token);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
    }

    private static ProviderConfiguration Configuration()
    {
        ServiceModel entry = new(Guid.NewGuid(), "Groq STT", ProviderConnectionType.Groq,
            ProviderCatalog.DefaultEndpoint(ProviderConnectionType.Groq), "whisper-large-v3-turbo");
        return new()
        {
            Stt = new()
            {
                Models = [entry],
                ActiveId = entry.Id
            }
        };
    }

    private sealed class Keys : IProviderCredentialStore
    {
        public List<Guid> Reads { get; } = [];
        public bool Missing
        {
            get; set;
        }
        public Task<string?> ReadKeyAsync(Guid id)
        {
            Reads.Add(id);
            return Task.FromResult(Missing ? null : "key-" + id);
        }

        public Task<bool> HasKeyAsync(Guid id) => Task.FromResult(!Missing);
        public Task WriteKeyAsync(Guid id, string key) => Task.CompletedTask;
        public Task DeleteKeyAsync(Guid id) => Task.CompletedTask;
    }

    private sealed class RecordingHttp(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public int Calls
        {
            get; private set;
        }
        public HttpMethod? Method
        {
            get; private set;
        }
        public Uri? Endpoint
        {
            get; private set;
        }
        public string? Authorization
        {
            get; private set;
        }
        public Dictionary<string, string> Fields { get; } = [];
        public byte[]? File
        {
            get; private set;
        }
        public string? FileType
        {
            get; private set;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            Method = request.Method;
            Endpoint = request.RequestUri;
            Authorization = request.Headers.Authorization?.ToString();
            if (request.Content is MultipartFormDataContent form)
            {
                foreach (HttpContent part in form)
                {
                    string name = part.Headers.ContentDisposition!.Name!.Trim('"');
                    if (name == "file")
                    {
                        File = await part.ReadAsByteArrayAsync(token);
                        FileType = part.Headers.ContentType?.MediaType;
                    }
                    else
                    {
                        Fields[name] = await part.ReadAsStringAsync(token);
                    }
                }
            }

            return new(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed class BlockingHttp : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            await Task.Delay(Timeout.Infinite, token);
            return new(HttpStatusCode.OK);
        }
    }
}
