using AuditLog.Api.Filter;
using AuditLog.Api.Helper;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Xunit;

namespace AuditLog.Tests.Filter;

/// <summary>
/// 
/// </summary>
public class AuditEventRequestValidatorTests
{
    private static (ActionExecutingContext Context, HttpContext Http) Run(string? key)
    {
        var http = new DefaultHttpContext();
        if (key is not null) http.Request.Headers["Idempotency-Key"] = key;

        var context = new ActionExecutingContext(
            new ActionContext(http, new RouteData(), new ActionDescriptor()),
            new List<IFilterMetadata>(),
            new Dictionary<string, object?>(),
            new object());

        new IdempotencyKeyRequiredAttribute().OnActionExecuting(context);
        return (context, http);
    }

    [Fact]
    public void Missing_header_returns_400() =>
        Assert.IsType<BadRequestObjectResult>(Run(null).Context.Result);

    [Fact]
    public void Blank_header_returns_400() =>
        Assert.IsType<BadRequestObjectResult>(Run("   ").Context.Result);

    [Fact]
    public void Valid_header_is_stored_for_the_controller()
    {
        var (context, http) = Run(" abc-777 ");
        Assert.Null(context.Result);
        Assert.Equal("abc-777", http.Items[CommonConstants.IdempotencyKeyItem]);
    }
}
