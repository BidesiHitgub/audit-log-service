using System.Text.Json;

namespace AuditLog.Api.Model.Request;

public class CreateAuditEventRequest
{
    public string? EventType { get; set; }
    public string? ActorId { get; set; }
    public string? ResourceType { get; set; }
    public string? ResourceId { get; set; }
    public JsonElement Payload { get; set; }
    // Dot paths into the payload, for example "account.number". Their real values are kept apart.
    public List<string>? SensitiveFields { get; set; }
}
