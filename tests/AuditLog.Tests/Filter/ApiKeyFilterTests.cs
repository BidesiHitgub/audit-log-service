using AuditLog.Api.Filter;
using AuditLog.Api.Helper;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace AuditLog.Tests.Filter;

public class ApiKeyFilterTests
{
    private static AuthorizationFilterContext Run(ApiRole required, string? key)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ApiKeys:Writer"] = "w-key",
                ["ApiKeys:Reader"] = "r-key",
                ["ApiKeys:Admin"] = "a-key"
            })
            .Build();

        var http = new DefaultHttpContext();
        if (key is not null) http.Request.Headers["X-Api-Key"] = key;

        var context = new AuthorizationFilterContext(
            new ActionContext(http, new RouteData(), new ActionDescriptor()), []);

        new ApiKeyFilter(required, config).OnAuthorization(context);
        return context;
    }

    private static void AssertForbidden(AuthorizationFilterContext context) =>
        Assert.Equal(403, Assert.IsType<StatusCodeResult>(context.Result).StatusCode);

    [Fact]
    public void Missing_key_returns_401() =>
        Assert.IsType<UnauthorizedResult>(Run(ApiRole.Reader, null).Result);

    [Fact]
    public void Wrong_key_returns_401() =>
        Assert.IsType<UnauthorizedResult>(Run(ApiRole.Writer, "nope").Result);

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
}