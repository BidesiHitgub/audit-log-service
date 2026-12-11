using AuditLog.Api.Model.Request;
using AuditLog.Api.Validation;
using System.Text.Json;
using Xunit;

namespace AuditLog.Tests.Validation;

public class AuditEventRequestValidatorTests
{
    private const int Max = 65536;

    private static CreateAuditEventRequest Valid(string payloadJson = """{"ip":"10.0.0.1"}""") => new()
    {
        EventType = "USER_LOGIN",
        ActorId = "ravi",
        ResourceType = "CLIENT_ACCOUNT",
        ResourceId = "ACC-123",
        Payload = JsonSerializer.Deserialize<JsonElement>(payloadJson)
    };

    [Fact]
    public void Valid_request_has_no_errors() =>
        Assert.Empty(AuditEventRequestValidator.Validate(Valid(), Max));

    [Fact]
    public void Nested_payload_is_allowed() =>
        Assert.Empty(AuditEventRequestValidator.Validate(Valid("""{"a":{"b":[1,2]}}"""), Max));

    [Theory]
    [InlineData("[1,2]")]
    [InlineData("\"text\"")]
    [InlineData("5")]
    [InlineData("null")]
    public void Payload_that_is_not_an_object_is_rejected(string payloadJson) =>
        Assert.Contains("payload must be a JSON object.",
            AuditEventRequestValidator.Validate(Valid(payloadJson), Max));

    [Fact]
    public void Missing_payload_is_rejected()
    {
        var request = Valid();
        request.Payload = default;
        Assert.Contains("payload must be a JSON object.", AuditEventRequestValidator.Validate(request, Max));
    }

    [Fact]
    public void Payload_above_the_limit_is_rejected()
    {
        var big = "{\"x\":\"" + new string('a', Max) + "\"}";
        Assert.Single(AuditEventRequestValidator.Validate(Valid(big), Max));
    }

    [Fact]
    public void Missing_or_blank_fields_are_reported()
    {
        var request = Valid();
        request.EventType = null;
        request.ActorId = "  ";
        var errors = AuditEventRequestValidator.Validate(request, Max);
        Assert.Contains("eventType is required.", errors);
        Assert.Contains("actorId is required.", errors);
    }

    // ---- sensitive fields ----

    private static CreateAuditEventRequest WithSensitive(string payloadJson, params string[] paths)
    {
        var request = Valid(payloadJson);
        request.SensitiveFields = paths.ToList();
        return request;
    }

    private const string AccountPayload = """{"account":{"number":"1234567890"},"name":"Ravi","age":30,"active":true}""";

    [Fact]
    public void Sensitive_field_that_leads_to_a_string_is_valid() =>
        Assert.Empty(AuditEventRequestValidator.Validate(WithSensitive(AccountPayload, "account.number"), Max));

    [Fact]
    public void Sensitive_field_that_leads_to_a_number_is_valid() =>
        Assert.Empty(AuditEventRequestValidator.Validate(WithSensitive(AccountPayload, "age"), Max));

    [Fact]
    public void Several_sensitive_fields_are_valid() =>
        Assert.Empty(AuditEventRequestValidator.Validate(WithSensitive(AccountPayload, "account.number", "name", "age"), Max));

    [Fact]
    public void No_sensitive_fields_is_valid()
    {
        var request = Valid();
        request.SensitiveFields = null;
        Assert.Empty(AuditEventRequestValidator.Validate(request, Max));

        request.SensitiveFields = [];
        Assert.Empty(AuditEventRequestValidator.Validate(request, Max));
    }

    [Theory]
    [InlineData("missing")]          // not in the payload
    [InlineData("account.missing")]  // a nested field that is not there
    [InlineData("account")]          // an object, not a value
    [InlineData("active")]           // a boolean
    [InlineData("name.x")]           // through a string
    public void Sensitive_field_that_does_not_lead_to_a_string_or_a_number_is_rejected(string path)
    {
        var errors = AuditEventRequestValidator.Validate(WithSensitive(AccountPayload, path), Max);

        Assert.Single(errors);
        Assert.Contains(path, errors[0]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_sensitive_path_is_rejected(string path) =>
        Assert.Contains("sensitiveFields must not contain an empty path.",
            AuditEventRequestValidator.Validate(WithSensitive(AccountPayload, path), Max));

    [Fact]
    public void Same_sensitive_path_twice_is_rejected() =>
        Assert.Contains("sensitiveFields contains 'account.number' more than once.",
            AuditEventRequestValidator.Validate(WithSensitive(AccountPayload, "account.number", "account.number"), Max));

    [Fact]
    public void More_than_twenty_sensitive_paths_are_rejected()
    {
        var paths = Enumerable.Range(1, 21).Select(i => $"f{i}").ToArray();
        var fields = string.Join(",", paths.Select(p => $"\"{p}\":\"v\""));

        var errors = AuditEventRequestValidator.Validate(WithSensitive("{" + fields + "}", paths), Max);

        Assert.Single(errors);
        Assert.Contains("at most 20", errors[0]);
    }

    [Fact]
    public void Exactly_twenty_sensitive_paths_are_valid()
    {
        var paths = Enumerable.Range(1, 20).Select(i => $"f{i}").ToArray();
        var fields = string.Join(",", paths.Select(p => $"\"{p}\":\"v\""));

        Assert.Empty(AuditEventRequestValidator.Validate(WithSensitive("{" + fields + "}", paths), Max));
    }

    [Fact]
    public void Sensitive_fields_are_not_checked_when_the_payload_is_not_an_object()
    {
        var request = Valid("[1,2]");
        request.SensitiveFields = ["a"];

        var errors = AuditEventRequestValidator.Validate(request, Max);

        Assert.Single(errors);
        Assert.Equal("payload must be a JSON object.", errors[0]);
    }
}