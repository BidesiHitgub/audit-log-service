using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AuditLog.Api.Hashing;

/// <summary>
/// 
/// </summary>
public static class CanonicalJson
{
    // Canonical form of any JSON text (used for the payload).
    public static string Canonicalize(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return Write(w => WriteElement(w, doc.RootElement));
    }

    // The five event fields as ONE JSON object with keys in sorted order.
    // This text is what contentHash is computed from.
    public static string ForEvent(string eventType, string actorId, string resourceType,
                                  string resourceId, string payloadJson)
    {
        using var doc = JsonDocument.Parse(payloadJson);
        return Write(w =>
        {
            w.WriteStartObject();
            w.WriteString("actorId", actorId);
            w.WriteString("eventType", eventType);
            w.WritePropertyName("payload");
            WriteElement(w, doc.RootElement);
            w.WriteString("resourceId", resourceId);
            w.WriteString("resourceType", resourceType);
            w.WriteEndObject();
        });
    }

    private static string Write(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))   // default options: no spaces, no indentation
        {
            write(writer);
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteElement(Utf8JsonWriter w, JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                w.WriteStartObject();
                foreach (var p in e.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    w.WritePropertyName(p.Name);
                    WriteElement(w, p.Value);
                }
                w.WriteEndObject();
                break;
            case JsonValueKind.Array:
                w.WriteStartArray();
                foreach (var item in e.EnumerateArray()) WriteElement(w, item);
                w.WriteEndArray();
                break;
            case JsonValueKind.String: w.WriteStringValue(e.GetString()); break;
            case JsonValueKind.Number: w.WriteRawValue(NormalizeNumber(e)); break;
            case JsonValueKind.True: w.WriteBooleanValue(true); break;
            case JsonValueKind.False: w.WriteBooleanValue(false); break;
            case JsonValueKind.Null: w.WriteNullValue(); break;
        }
    }

    private static string NormalizeNumber(JsonElement e)
    {
        // 1.50, 1.5 and 1.500 all become 1.5
        if (e.TryGetDecimal(out var d))
            return d.ToString("0.############################", CultureInfo.InvariantCulture);
        return e.GetRawText();
    }
}
