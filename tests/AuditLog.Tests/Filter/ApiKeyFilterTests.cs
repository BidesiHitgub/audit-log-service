using AuditLog.Api.Filter;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace AuditLog.Test.Filter;

public class ApiKeyFilterTests
{
    private static AuthorizationFilterContext Run(ApiRole required, string? key, bool regulatorConfigured = true)
    {
        var values = new Dictionary<string, string?>
        {
            ["ApiKeys:Writer"] = "w-key",
            ["ApiKeys:Reader"] = "r-key",
            ["ApiKeys:Admin"] = "a-key"
        };
        if (regulatorConfigured) values["ApiKeys:Regulator"] = "g-key";

        var config = new ConfigurationBuilder().AddInMemoryCollection(values).Build();

        var http = new DefaultHttpContext();
        if (key is not null) http.Request.Headers["X-Api-Key"] = key;

        var context = new AuthorizationFilterContext(
            new ActionContext(http, new RouteData(), new ActionDescriptor()), []);

        new ApiKeyFilter(required, config).OnAuthorization(context);
        return context;
    }

    private static void AssertForbidden(AuthorizationFilterContext context) =>
        Assert.Equal(403, Assert.IsType<StatusCodeResult>(context.Result).StatusCode);

    // ---- no key or a wrong key ----

    [Fact]
    public void Missing_key_returns_401() =>
        Assert.IsType<UnauthorizedResult>(Run(ApiRole.Reader, null).Result);

    [Fact]
    public void Wrong_key_returns_401() =>
        Assert.IsType<UnauthorizedResult>(Run(ApiRole.Writer, "nope").Result);

    // ---- reader, writer and admin ----

    [Fact]
    public void Reader_key_on_write_endpoint_returns_403() =>
        AssertForbidden(Run(ApiRole.Writer, "r-key"));

    [Fact]
    public void Writer_key_on_write_endpoint_is_allowed() =>
        Assert.Null(Run(ApiRole.Writer, "w-key").Result);

    [Fact]
    public void Reader_key_on_read_endpoint_is_allowed() =>
        Assert.Null(Run(ApiRole.Reader, "r-key").Result);

    [Fact]
    public void Writer_key_on_read_endpoint_is_allowed() =>
        Assert.Null(Run(ApiRole.Reader, "w-key").Result);

    [Fact]
    public void Admin_key_on_admin_endpoint_is_allowed() =>
        Assert.Null(Run(ApiRole.Admin, "a-key").Result);

    [Fact]
    public void Admin_key_on_read_endpoint_is_allowed() =>
        Assert.Null(Run(ApiRole.Reader, "a-key").Result);

    [Fact]
    public void Writer_key_on_admin_endpoint_returns_403() =>
        AssertForbidden(Run(ApiRole.Admin, "w-key"));

    [Fact]
    public void Reader_key_on_admin_endpoint_returns_403() =>
        AssertForbidden(Run(ApiRole.Admin, "r-key"));

    [Fact]
    public void Admin_key_on_write_endpoint_returns_403() =>
        AssertForbidden(Run(ApiRole.Writer, "a-key"));

    // ---- the regulator key works on the compliance endpoint only ----

    [Fact]
    public void Regulator_key_on_regulator_endpoint_is_allowed() =>
        Assert.Null(Run(ApiRole.Regulator, "g-key").Result);

    [Fact]
    public void Regulator_key_on_read_endpoint_returns_403() =>
        AssertForbidden(Run(ApiRole.Reader, "g-key"));

    [Fact]
    public void Regulator_key_on_write_endpoint_returns_403() =>
        AssertForbidden(Run(ApiRole.Writer, "g-key"));

    [Fact]
    public void Regulator_key_on_admin_endpoint_returns_403() =>
        AssertForbidden(Run(ApiRole.Admin, "g-key"));

    [Theory]
    [InlineData("r-key")]
    [InlineData("w-key")]
    [InlineData("a-key")]
    public void Other_keys_on_regulator_endpoint_return_403(string key) =>
        AssertForbidden(Run(ApiRole.Regulator, key));

    [Fact]
    public void Regulator_key_that_is_not_configured_is_not_accepted() =>
        Assert.IsType<UnauthorizedResult>(Run(ApiRole.Regulator, "g-key", regulatorConfigured: false).Result);
}