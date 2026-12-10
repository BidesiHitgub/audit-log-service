using AuditLog.Api.Hashing;
using AuditLog.Api.Helper;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using System.Security.Cryptography;
using System.Text;

namespace AuditLog.Api.Filter;

public enum ApiRole { Reader, Writer, Admin }

// Usage: [RequireApiKey(ApiRole.Writer)] on a controller or action.
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class RequireApiKeyAttribute : TypeFilterAttribute
{
    public RequireApiKeyAttribute(ApiRole role) : base(typeof(ApiKeyFilter))
    {
        Arguments = [role];
    }
}

public class ApiKeyFilter(ApiRole required, IConfiguration config) : IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var provided = context.HttpContext.Request.Headers[CommonConstants.ApiKeyHeader].ToString();
        var actual = Identify(provided);

        if (actual is null)
        {
            context.Result = new UnauthorizedResult();   // 401: key missing or invalid
            return;
        }

        // Any valid key can read. Writing needs the writer key and archiving needs the admin key.
        if (required != ApiRole.Reader && actual != required)
        {
            context.Result = new StatusCodeResult(StatusCodes.Status403Forbidden);
        }
    }

    private ApiRole? Identify(string provided)
    {
        if (provided.Length == 0) return null;
        if (Matches(provided, config["ApiKeys:Writer"])) return ApiRole.Writer;
        if (Matches(provided, config["ApiKeys:Reader"])) return ApiRole.Reader;
        if (Matches(provided, config["ApiKeys:Admin"])) return ApiRole.Admin;
        return null;
    }

    // Fixed-time comparison, so response time does not reveal how much of a key was correct.
    private static bool Matches(string provided, string? expected) =>
        !string.IsNullOrEmpty(expected) &&
        CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(provided), Encoding.UTF8.GetBytes(expected));
}