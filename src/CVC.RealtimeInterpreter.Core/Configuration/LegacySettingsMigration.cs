using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using CVC.RealtimeInterpreter.Core.Providers;

namespace CVC.RealtimeInterpreter.Core.Configuration;

/// <summary>
/// Converts schema 1 provider connections and assignments into per-service model lists. Keep only what
/// the user was actually using: assigned models, plus every model of a user-added connection. Models outside
/// the built-in catalog are dropped, except on OpenAI-compatible connections.
/// </summary>
internal static class LegacySettingsMigration
{
    public static void UpgradeToSchema2(JsonObject root)
    {
        if (root["Providers"] is JsonObject providers)
        {
            root["Providers"] = ConvertProviders(providers);
        }

        root["SchemaVersion"] = 2;
    }

    private static JsonObject ConvertProviders(JsonObject legacy)
    {
        if (legacy["Profiles"] is not JsonArray profiles)
        {
            return legacy;
        }

        JsonObject result = [];
        foreach (ProviderCapability role in ProviderCatalog.Roles)
        {
            List<ServiceModel> entries = [];
            Guid? active = null;
            string roleName = role.ToString();
            JsonObject? assignment = legacy[roleName] as JsonObject;
            Guid? assignedProvider = ReadGuid(assignment?["ProviderId"]);
            string? assignedModel = assignment?["ModelId"]?.GetValue<string>();

            foreach (JsonObject profile in profiles.OfType<JsonObject>())
            {
                Guid? id = ReadGuid(profile["Id"]);
                string name = profile["Name"]?.GetValue<string>() ?? string.Empty;
                string endpoint = profile["Endpoint"]?.GetValue<string>() ?? string.Empty;
                bool builtIn = profile["IsBuiltIn"]?.GetValue<bool>() == true;
                if (id is null || !TryReadEnum(profile["ConnectionType"], out ProviderConnectionType type) ||
                    profile["Models"] is not JsonArray models)
                {
                    continue;
                }

                foreach (JsonObject model in models.OfType<JsonObject>())
                {
                    string modelId = model["Id"]?.GetValue<string>() ?? string.Empty;
                    bool isAssigned = id == assignedProvider && modelId == assignedModel;
                    if (!TryReadEnum(model["Capabilities"], out ProviderCapability capabilities) ||
                        !capabilities.HasFlag(role) || (builtIn && !isAssigned) ||
                        ProviderCatalog.Find(type, role, modelId) is null)
                    {
                        continue;
                    }

                    ServiceModel entry = new(Guid.NewGuid(), name, type, endpoint, modelId, null, id);
                    entries.Add(entry);
                    if (isAssigned)
                    {
                        active = entry.Id;
                    }
                }
            }

            result[roleName] = JsonSerializer.SerializeToNode(new ServiceSection
            {
                Models = [.. entries],
                ActiveId = active
            }, SerializerOptions);
        }

        return result;
    }

    private static Guid? ReadGuid(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue(out string? text) && Guid.TryParse(text, out Guid id) ? id : null;

    private static bool TryReadEnum<T>(JsonNode? node, out T value) where T : struct, Enum
    {
        value = default;
        if (node is not JsonValue json)
        {
            return false;
        }

        string? text = json.TryGetValue(out string? name) ? name : json.TryGetValue(out int number) ? number.ToString() : null;
        return text is not null && Enum.TryParse(text, true, out value);
    }

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        Converters = { new JsonStringEnumConverter() }
    };
}
