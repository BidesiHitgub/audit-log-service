using System.Text.Json;
using System.Text.Json.Nodes;

namespace AuditLog.Api.Redaction;

public static class SensitivePayload
{
    // Reads the value at a dot path such as "account.number". It returns null when the path does not
    // lead to a string or a number.
    public static string? ReadValue(JsonElement payload, string path)
    {
        var current = payload;
        foreach (var part in path.Split('.'))
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(part, out var next))
                return null;
            current = next;
        }

        return current.ValueKind switch
        {
            JsonValueKind.String => current.GetString(),
            JsonValueKind.Number => current.GetRawText(),
            _ => null
        };
    }

    // Puts the commitment in the place of the real value, for every path.
    public static string Replace(string payloadJson, IReadOnlyDictionary<string, string> commitmentsByPath)
    {
        var root = JsonNode.Parse(payloadJson)!;
        foreach (var (path, commitment) in commitmentsByPath)
        {
            var parts = path.Split('.');
            var node = root;
            for (var i = 0; i < parts.Length - 1; i++)
                node = node![parts[i]];
            node![parts[^1]] = JsonValue.Create(commitment);
        }
        return root.ToJsonString();
    }
}