using AuditLog.Api.Helper;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace AuditLog.Api.Filter;

/// <summary>
/// 
/// </summary>
public class IdempotencyKeyRequiredAttribute: ActionFilterAttribute
{
    public override void OnActionExecuting(ActionExecutingContext context)
    {
        var key = context.HttpContext.Request.Headers[CommonConstants.IdempotencyKeyHeader].ToString().Trim();

        if (key.Length == 0)
        {
            context.Result = new BadRequestObjectResult(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = $"The {CommonConstants.IdempotencyKeyHeader} header is required."
            });
            return;
        }

        context.HttpContext.Items[CommonConstants.IdempotencyKeyItem] = key;
    }
}
