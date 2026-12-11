using System.Text.Json;
using AuditLog.Api.Redaction;
using Xunit;

namespace AuditLog.Test.Redaction;

public class SensitivePayloadTests
{
    private const string Payload = """
        {
          "name": "Ravi",
          "age": 30,
          "price": 12.50,
          "active": true,
          "nothing": null,
          "tags": ["a"],
          "account": { "number": "1234567890", "meta": { "id": 7 } }
        }
        """;

    private static JsonElement Parse(string json) => JsonSerializer.Deserialize<JsonElement>(json);

    private static string? Read(string path) => SensitivePayload.ReadValue(Parse(Payload), path);

    // ---- ReadValue: finding the real value ----

    [Theory]
    [InlineData("name", "Ravi")]
    [InlineData("age", "30")]
    [InlineData("account.number", "1234567890")]
    [InlineData("account.meta.id", "7")]
    public void A_string_or_a_number_is_read_as_text(string path, string expected) =>
        Assert.Equal(expected, Read(path));

    [Fact]
    public void A_number_keeps_the_text_it_was_sent_with() =>
        Assert.Equal("12.50", Read("price"));

    [Theory]
    [InlineData("active")]            // a boolean
    [InlineData("nothing")]           // a null
    [InlineData("tags")]              // an array
    [InlineData("account")]           // an object
    [InlineData("account.meta")]      // an object
    [InlineData("missing")]           // a field that is not there
    [InlineData("account.missing")]   // a nested field that is not there
    [InlineData("name.x")]            // a path that goes through a string
    [InlineData("")]                  // an empty path
    [InlineData("account..number")]   // an empty part in the path
    public void A_path_that_does_not_lead_to_a_string_or_a_number_gives_null(string path) =>
        Assert.Null(Read(path));

    // ---- Replace: putting the commitment in the place of the value ----

    [Fact]
    public void A_nested_value_is_replaced_by_the_commitment()
    {
        var result = Parse(SensitivePayload.Replace(Payload,
            new Dictionary<string, string> { ["account.number"] = "sha256:abc" }));

        Assert.Equal("sha256:abc", result.GetProperty("account").GetProperty("number").GetString());
    }

    [Fact]
    public void A_top_level_value_is_replaced_by_the_commitment()
    {
        var result = Parse(SensitivePayload.Replace(Payload,
            new Dictionary<string, string> { ["name"] = "sha256:def" }));

        Assert.Equal("sha256:def", result.GetProperty("name").GetString());
    }

    [Fact]
    public void Several_paths_are_replaced_together()
    {
        var result = Parse(SensitivePayload.Replace(Payload, new Dictionary<string, string>
        {
            ["account.number"] = "sha256:one",
            ["name"] = "sha256:two",
            ["account.meta.id"] = "sha256:three"
        }));

        Assert.Equal("sha256:one", result.GetProperty("account").GetProperty("number").GetString());
        Assert.Equal("sha256:two", result.GetProperty("name").GetString());
        Assert.Equal("sha256:three", result.GetProperty("account").GetProperty("meta").GetProperty("id").GetString());
    }

    [Fact]
    public void A_number_is_replaced_by_a_string()
    {
        var result = Parse(SensitivePayload.Replace(Payload,
            new Dictionary<string, string> { ["age"] = "sha256:age" }));

        Assert.Equal(JsonValueKind.String, result.GetProperty("age").ValueKind);
        Assert.Equal("sha256:age", result.GetProperty("age").GetString());
    }

    [Fact]
    public void Fields_that_are_not_listed_stay_as_they_were()
    {
        var result = Parse(SensitivePayload.Replace(Payload,
            new Dictionary<string, string> { ["account.number"] = "sha256:abc" }));

        Assert.Equal("Ravi", result.GetProperty("name").GetString());
        Assert.Equal(30, result.GetProperty("age").GetInt32());
        Assert.Equal(12.50m, result.GetProperty("price").GetDecimal());
        Assert.True(result.GetProperty("active").GetBoolean());
        Assert.Equal(JsonValueKind.Null, result.GetProperty("nothing").ValueKind);
        Assert.Equal(7, result.GetProperty("account").GetProperty("meta").GetProperty("id").GetInt32());
    }

    [Fact]
    public void The_real_value_is_not_in_the_result_any_more()
    {
        var replaced = SensitivePayload.Replace(Payload,
            new Dictionary<string, string> { ["account.number"] = "sha256:abc" });

        Assert.DoesNotContain("1234567890", replaced);
    }

    [Fact]
    public void Reading_a_replaced_path_gives_the_commitment_and_not_the_real_value()
    {
        var replaced = SensitivePayload.Replace(Payload,
            new Dictionary<string, string> { ["account.number"] = "sha256:abc" });

        Assert.Equal("sha256:abc", SensitivePayload.ReadValue(Parse(replaced), "account.number"));
    }
}