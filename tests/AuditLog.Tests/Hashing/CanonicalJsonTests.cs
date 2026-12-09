using AuditLog.Api.Hashing;
using System;
using System.Collections.Generic;
using System.Text;

namespace AuditLog.Tests.Hashing;

public class CanonicalJsonTests
{
    [Fact]
    public void Key_order_does_not_change_output() =>
        Assert.Equal(
            CanonicalJson.Canonicalize("""{"a":1,"b":2}"""),
            CanonicalJson.Canonicalize("""{"b":2,"a":1}"""));

    [Fact]
    public void Whitespace_does_not_change_output() =>
        Assert.Equal(
            CanonicalJson.Canonicalize("""{"a":1,"b":2}"""),
            CanonicalJson.Canonicalize("""{ "a" : 1,  "b" : 2 }"""));

    [Fact]
    public void Nested_keys_are_sorted() =>
        Assert.Equal(
            """{"a":0,"b":{"c":2,"d":1}}""",
            CanonicalJson.Canonicalize("""{"b":{"d":1,"c":2},"a":0}"""));

    [Fact]
    public void Array_order_is_kept() =>
        Assert.NotEqual(
            CanonicalJson.Canonicalize("[1,2]"),
            CanonicalJson.Canonicalize("[2,1]"));

    [Fact]
    public void Equal_numbers_give_same_output() =>
        Assert.Equal(
            CanonicalJson.Canonicalize("""{"x":1.50}"""),
            CanonicalJson.Canonicalize("""{"x":1.5}"""));

    [Fact]
    public void Null_is_kept() =>
        Assert.NotEqual(
            CanonicalJson.Canonicalize("""{"a":null}"""),
            CanonicalJson.Canonicalize("{}"));

    [Fact]
    public void Event_content_has_fixed_known_output() =>
        Assert.Equal(
            """{"actorId":"ravi","eventType":"USER_LOGIN","payload":{"a":{"c":3,"d":2},"b":1},"resourceId":"ACC-123","resourceType":"CLIENT_ACCOUNT"}""",
            CanonicalJson.ForEvent("USER_LOGIN", "ravi", "CLIENT_ACCOUNT", "ACC-123",
                                   """{"b":1,"a":{"d":2,"c":3}}"""));
}
