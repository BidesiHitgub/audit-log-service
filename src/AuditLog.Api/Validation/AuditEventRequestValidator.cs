using AuditLog.Api.Model.Request;
using AuditLog.Api.Redaction;
using System.Text;
using System.Text.Json;

namespace AuditLog.Api.Validation;

public static class AuditEventRequestValidator
{
    private const int MaxSensitiveFields = 20;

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
        else
        {
            if (Encoding.UTF8.GetByteCount(request.Payload.GetRawText()) > maxPayloadBytes)
                errors.Add($"payload must not be larger than {maxPayloadBytes} bytes.");

            ValidateSensitiveFields(errors, request);
        }

        return errors;
    }

    private static void ValidateSensitiveFields(List<string> errors, CreateAuditEventRequest request)
    {
        var paths = request.SensitiveFields;
        if (paths is null || paths.Count == 0) return;

        if (paths.Count > MaxSensitiveFields)
        {
            errors.Add($"sensitiveFields can hold at most {MaxSensitiveFields} paths.");
            return;
        }

        var seen = new HashSet<string>();
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                errors.Add("sensitiveFields must not contain an empty path.");
                continue;
            }
            if (!seen.Add(path))
            {
                errors.Add($"sensitiveFields contains '{path}' more than once.");
                continue;
            }
            if (SensitivePayload.ReadValue(request.Payload, path) is null)
                errors.Add($"sensitiveFields path '{path}' must lead to a string or a number in the payload.");
        }
    }

    private static void Require(List<string> errors, string name, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            errors.Add($"{name} is required.");
    }
}