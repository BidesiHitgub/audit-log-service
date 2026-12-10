using AuditLog.Api.Filter;
using AuditLog.Api.Hashing;
using AuditLog.Api.Helper;
using AuditLog.Api.Interface;
using AuditLog.Api.Model.Request;
using AuditLog.Api.Model.Response;
using Microsoft.AspNetCore.Mvc;

namespace AuditLog.Api.Controllers;

[Route("audit/events")]
[ApiController]
public class AuditEventsController(IAuditWriteService writeService) : ControllerBase
{
    [HttpPost]
    [RequireApiKey(ApiRole.Writer)]
    [IdempotencyKeyRequired]
    public async Task<IActionResult> Create([FromBody] CreateAuditEventRequest request, CancellationToken ct)
    {
        var key = (string)HttpContext.Items[CommonConstants.IdempotencyKeyItem]!;
        var result = await writeService.WriteAsync(key, request, ct);

        switch (result.Outcome)
        {
            case WriteOutcome.Created:
                return StatusCode(StatusCodes.Status201Created, AuditEventResponse.From(result.Event!));

            case WriteOutcome.Duplicate:
                return Ok(AuditEventResponse.From(result.Event!));

            case WriteOutcome.Conflict:
                return Conflict(new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
                    Title = "This Idempotency-Key was already used with different data."
                });

            default:
                var problem = new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "The request is not valid."
                };
                problem.Extensions["errors"] = result.Errors;
                return BadRequest(problem);
        }
    }
}
