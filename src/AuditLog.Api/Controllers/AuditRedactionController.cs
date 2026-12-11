using AuditLog.Api.Filter;
using AuditLog.Api.Interfaces;
using AuditLog.Api.Model.Request;
using Microsoft.AspNetCore.Mvc;

namespace AuditLog.Api.Controllers;

[ApiController]
[Route("audit/redact")]
public class AuditRedactionController(IAuditRedactionService redactionService) : ControllerBase
{
    // Only the admin key can redact. Redaction removes a real value for good.
    [HttpPost]
    [RequireApiKey(ApiRole.Admin)]
    public async Task<IActionResult> Redact([FromBody] RedactRequest request, CancellationToken ct)
    {
        var result = await redactionService.RedactAsync(request, ct);

        switch (result.Outcome)
        {
            case RedactionOutcome.Redacted:
                return Ok(new { status = "redacted" });

            case RedactionOutcome.AlreadyRedacted:
                return Ok(new { status = "alreadyRedacted" });

            case RedactionOutcome.NotFound:
                return NotFound(new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "No sensitive value was stored for this sequence and field."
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