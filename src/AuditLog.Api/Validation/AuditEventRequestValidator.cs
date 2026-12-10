using AuditLog.Api.Model.Request;
using System.Text;
using System.Text.Json;

namespace AuditLog.Api.Validation;

public static class AuditEventRequestValidator
{
    public static List<string> Validate(CreateAuditEventRequest request, int maxPayloadBytes)
    {
        var errors = new List<string>();

        Require(errors, "eventType", request.EventType);
        Require(errors, "actorId", request.ActorId);
        Require(errors, "resourceType", request.ResourceType);
        Require(errors, "resourceId", request.ResourceId);

        if (request.Payload.ValueKind != JsonValueKind.Object)
        {
            errors.Add("payload must be a JSON object.");
        }
        else if (Encoding.UTF8.GetByteCount(request.Payload.GetRawText()) > maxPayloadBytes)
        {
            errors.Add($"payload must not be larger than {maxPayloadBytes} bytes.");
        }

        return errors;
    }

    private static void Require(List<string> errors, string name, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            errors.Add($"{name} is required.");
    }
}
