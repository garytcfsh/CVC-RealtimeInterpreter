using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CVC.RealtimeInterpreter.Core.Configuration;
using CVC.RealtimeInterpreter.Core.Transcripts;

namespace CVC.RealtimeInterpreter.Core.Providers.OpenAi;

public sealed class OpenAiSpeechSynthesisService(HttpClient http, Uri endpoint, string key, string model,
    string? instructions = null) : ISpeechSynthesisService
{
    private const int MaximumAudioBytes = 20 * 1024 * 1024;
    private const int MaximumErrorBytes = 64 * 1024;

    public async Task<ReadOnlyMemory<byte>> SynthesizeAsync(TranscriptSegment segment, SpeechVoice voice,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(segment.English) || segment.English.Length > 4000)
        {
            throw new LiveAiException(LiveAiFailure.InvalidRequest, ProviderCapability.SpeechGeneration);
        }

        using HttpRequestMessage request = new(HttpMethod.Post, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        Dictionary<string, object> payload = new()
        {
            ["model"] = model,
            ["input"] = segment.English,
            ["voice"] = voice == SpeechVoice.Male ? "onyx" : "nova",
            ["response_format"] = "wav"
        };
        if (!string.IsNullOrWhiteSpace(instructions))
        {
            payload["instructions"] = instructions;
        }

        request.Content = JsonContent.Create(payload);

        try
        {
            using HttpResponseMessage response = await http.SendAsync(request,
                HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            int limit = response.IsSuccessStatusCode ? MaximumAudioBytes : MaximumErrorBytes;
            byte[] body = await ReadBoundedAsync(response.Content, limit, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                try
                {
                    using JsonDocument error = JsonDocument.Parse(body);
                    throw ApiFailureParser.CreateException(error.RootElement, ProviderCapability.SpeechGeneration,
                        response.StatusCode);
                }
                catch (JsonException)
                {
                    using JsonDocument empty = JsonDocument.Parse("{}");
                    throw new LiveAiException(ApiFailureParser.FromError(empty.RootElement, response.StatusCode),
                        ProviderCapability.SpeechGeneration);
                }
            }

            if (body.Length < 44 || !body.AsSpan(0, 4).SequenceEqual("RIFF"u8) ||
                !body.AsSpan(8, 4).SequenceEqual("WAVE"u8))
            {
                throw new LiveAiException(LiveAiFailure.InvalidRequest, ProviderCapability.SpeechGeneration);
            }

            return body;
        }
        catch (LiveAiException)
        {
            throw;
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException)
        {
            throw new LiveAiException(LiveAiFailure.Network, ProviderCapability.SpeechGeneration);
        }
    }

    private static async Task<byte[]> ReadBoundedAsync(HttpContent content, int maximumBytes,
        CancellationToken cancellationToken)
    {
        await using Stream input = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using MemoryStream output = new();
        byte[] buffer = new byte[8192];
        int read;
        while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (output.Length + read > maximumBytes)
            {
                throw new LiveAiException(LiveAiFailure.InvalidRequest, ProviderCapability.SpeechGeneration);
            }

            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        return output.ToArray();
    }
}

public sealed class OpenAiSpeechSynthesisServiceFactory(IProviderCredentialStore credentials, HttpClient http)
{
    public async Task<ISpeechSynthesisService> CreateAsync(ProviderConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        ResolvedService assignment;
        try
        {
            assignment = configuration.Resolve(ProviderCapability.SpeechGeneration);
        }
        catch (InvalidDataException)
        {
            throw new LiveAiException(LiveAiFailure.MissingSelection, ProviderCapability.SpeechGeneration);
        }

        if (assignment.Entry.ConnectionType is not (ProviderConnectionType.OpenAi or ProviderConnectionType.OpenAiCompatible))
        {
            throw new LiveAiException(LiveAiFailure.UnsupportedProvider, ProviderCapability.SpeechGeneration);
        }

        string? key;
        try
        {
            key = await credentials.ReadKeyAsync(assignment.Entry.Id).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new LiveAiException(LiveAiFailure.MissingKey, ProviderCapability.SpeechGeneration);
        }

        if (string.IsNullOrWhiteSpace(key))
        {
            throw new LiveAiException(LiveAiFailure.MissingKey, ProviderCapability.SpeechGeneration);
        }

        key = key.Trim();
        if (key.Any(char.IsWhiteSpace) || key.Any(char.IsControl))
        {
            throw new LiveAiException(LiveAiFailure.Authentication, ProviderCapability.SpeechGeneration);
        }

        Uri endpoint = new(new Uri(assignment.Entry.Endpoint.TrimEnd('/') + "/"), "audio/speech");
        cancellationToken.ThrowIfCancellationRequested();
        return new OpenAiSpeechSynthesisService(http, endpoint, key, assignment.Model.Id, assignment.Prompt);
    }
}
