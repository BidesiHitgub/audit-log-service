using AuditLog.Api.Filter;
using AuditLog.Api.Interface;
using AuditLog.Api.Model.Request;
using Microsoft.AspNetCore.Mvc;

namespace AuditLog.Api.Controller;

[ApiController]
[Route("compliance/accounts/{accountId}/access")]
public class ComplianceController(IAuditComplianceService complianceService) : ControllerBase
{
    // Only the regulator key can ask. It reads only, and it works on no other endpoint.
    [HttpGet]
    [RequireApiKey(ApiRole.Regulator)]
    public async Task<IActionResult> Get(string accountId, [FromQuery] ComplianceAccessQuery query, CancellationToken ct)
    {
        var result = await complianceService.GetAccessAsync(accountId, query, ct);

        if (result.Outcome == ComplianceOutcome.Invalid)
        {
            var problem = new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "The request is not valid."
            };
            problem.Extensions["errors"] = result.Errors;
            return BadRequest(problem);
        }

        return Ok(result.Report);
    }
}