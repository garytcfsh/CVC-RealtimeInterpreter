using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using CVC.RealtimeInterpreter.Core.Providers.OpenAi;

namespace CVC.RealtimeInterpreter.Core.Providers.Groq;

/// <summary>Groq's Whisper file API. WAV payloads and response bodies stay bounded and in memory.</summary>
public sealed class GroqTranscriptionClient(HttpClient http, Uri baseEndpoint, string key, string model,
    string? prompt = null) : IChunkTranscriptionClient
{
    private readonly Uri endpoint = new(baseEndpoint.AbsoluteUri.TrimEnd('/') + "/");

    public async Task CheckConnectionAsync(CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = CreateRequest(HttpMethod.Get, "models/" + Uri.EscapeDataString(model));
        using JsonDocument document = await SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    public async Task<string> TranscribeAsync(ReadOnlyMemory<byte> pcm24KhzMono16, CancellationToken cancellationToken)
    {
        if (pcm24KhzMono16.Length is < 480 or > 196800 || pcm24KhzMono16.Length % 2 != 0)
        {
            throw new LiveAiException(LiveAiFailure.UnsupportedAudio, ProviderCapability.Stt);
        }

        using HttpRequestMessage request = CreateRequest(HttpMethod.Post, "audio/transcriptions");
        MultipartFormDataContent form = new();
        request.Content = form;
        ByteArrayContent audio = new(CreateWave(pcm24KhzMono16.Span));
        audio.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(audio, "file", "phrase.wav");
        form.Add(new StringContent(model), "model");
        form.Add(new StringContent("zh"), "language");
        form.Add(new StringContent("json"), "response_format");
        form.Add(new StringContent("0"), "temperature");
        if (!string.IsNullOrWhiteSpace(prompt))
        {
            form.Add(new StringContent(prompt), "prompt");
        }

        using JsonDocument document = await SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!document.RootElement.TryGetProperty("text", out JsonElement value) || value.ValueKind != JsonValueKind.String)
        {
            throw new LiveAiException(LiveAiFailure.InvalidRequest, ProviderCapability.Stt);
        }

        string text = value.GetString()!;
        return text.Length <= 16000 ? text.Trim() : throw new LiveAiException(LiveAiFailure.InvalidRequest, ProviderCapability.Stt);
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string path)
    {
        HttpRequestMessage request = new(method, new Uri(endpoint, path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return request;
    }

    private async Task<JsonDocument> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            using HttpResponseMessage response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token)
                .ConfigureAwait(false);
            await using Stream stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
            using MemoryStream body = new();
            byte[] buffer = new byte[8192];
            int count;
            while ((count = await stream.ReadAsync(buffer, deadline.Token).ConfigureAwait(false)) > 0)
            {
                if (body.Length + count > 256 * 1024)
                {
                    throw Failure(response.StatusCode);
                }

                body.Write(buffer, 0, count);
            }

            body.Position = 0;
            JsonDocument document;
            try
            {
                document = await JsonDocument.ParseAsync(body, cancellationToken: deadline.Token).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                throw Failure(response.StatusCode);
            }

            if (!response.IsSuccessStatusCode)
            {
                using (document)
                {
                    if (response.StatusCode == HttpStatusCode.PaymentRequired)
                    {
                        throw new LiveAiException(LiveAiFailure.QuotaExceeded, ProviderCapability.Stt);
                    }

                    if (document.RootElement.ValueKind == JsonValueKind.Object &&
                        document.RootElement.TryGetProperty("error", out JsonElement error) && error.ValueKind == JsonValueKind.Object)
                    {
                        throw ApiFailureParser.CreateException(document.RootElement, ProviderCapability.Stt, response.StatusCode);
                    }

                    throw Failure(response.StatusCode);
                }
            }

            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                document.Dispose();
                throw Failure(response.StatusCode);
            }

            return document;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new LiveAiException(LiveAiFailure.Network, ProviderCapability.Stt);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException)
        {
            throw new LiveAiException(LiveAiFailure.Network, ProviderCapability.Stt);
        }
    }

    private static LiveAiException Failure(HttpStatusCode status) => new(status switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => LiveAiFailure.Authentication,
        HttpStatusCode.PaymentRequired => LiveAiFailure.QuotaExceeded,
        HttpStatusCode.TooManyRequests => LiveAiFailure.RateLimited,
        >= HttpStatusCode.InternalServerError => LiveAiFailure.Network,
        _ => LiveAiFailure.InvalidRequest
    }, ProviderCapability.Stt);

    private static byte[] CreateWave(ReadOnlySpan<byte> pcm)
    {
        byte[] wave = new byte[44 + pcm.Length];
        "RIFF"u8.CopyTo(wave);
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(4), 36 + pcm.Length);
        "WAVEfmt "u8.CopyTo(wave.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(22), 1);
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(24), 24000);
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(28), 48000);
        BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(32), 2);
        BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(34), 16);
        "data"u8.CopyTo(wave.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(40), pcm.Length);
        pcm.CopyTo(wave.AsSpan(44));
        return wave;
    }
}
