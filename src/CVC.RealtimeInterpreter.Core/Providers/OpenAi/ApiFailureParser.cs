using System.Net;
using System.Text.Json;

namespace CVC.RealtimeInterpreter.Core.Providers.OpenAi;

public static class ApiFailureParser
{
    public static LiveAiException CreateException(JsonElement root, ProviderCapability role, HttpStatusCode? status = null)
    {
        JsonElement error = root.TryGetProperty("error", out JsonElement nested) ? nested : root;
        return new(FromError(root, status), role,
            SafeDiagnostic(error, "code", "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_.-"),
            SafeDiagnostic(error, "param", "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_.[]-"));
    }

    public static LiveAiFailure FromError(JsonElement root, HttpStatusCode? status = null)
    {
        JsonElement error = root.TryGetProperty("error", out JsonElement nested) ? nested : root;
        string? code = error.TryGetProperty("code", out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        return code switch
        {
            "insufficient_quota" or "billing_hard_limit_reached" => LiveAiFailure.QuotaExceeded,
            "invalid_api_key" or "authentication_error" => LiveAiFailure.Authentication,
            "rate_limit_exceeded" => LiveAiFailure.RateLimited,
            _ => status switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => LiveAiFailure.Authentication,
                HttpStatusCode.TooManyRequests => LiveAiFailure.RateLimited,
                >= HttpStatusCode.InternalServerError => LiveAiFailure.Network,
                _ => LiveAiFailure.InvalidRequest
            }
        };
    }

    private static string? SafeDiagnostic(JsonElement error, string property, string allowedCharacters)
    {
        if (!error.TryGetProperty(property, out JsonElement value) || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        string? text = value.GetString();
        return !string.IsNullOrEmpty(text) && text.Length <= 120 &&
            text.All(character => allowedCharacters.IndexOf(character) >= 0)
            ? text : null;
    }
}
