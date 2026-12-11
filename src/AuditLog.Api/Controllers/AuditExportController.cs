using AuditLog.Api.Filter;
using AuditLog.Api.Interface;
using AuditLog.Api.Interfaces;
using AuditLog.Api.Models.RequestModel;
using Microsoft.AspNetCore.Mvc;

namespace AuditLog.Api.Controller;

[ApiController]
[Route("audit/export")]
public class AuditExportController(IAuditExportService exportService) : ControllerBase
{
    // Any valid key can export. An export only reads.
    [HttpGet]
    [RequireApiKey(ApiRole.Reader)]
    public async Task<IActionResult> Get([FromQuery] ExportQuery query, CancellationToken ct)
    {
        var result = await exportService.ExportAsync(query, ct);

        if (result.Outcome == ExportOutcome.Invalid)
        {
            var problem = new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "The request is not valid."
            };
            problem.Extensions["errors"] = result.Errors;
            return BadRequest(problem);
        }

        return Ok(result.Bundle);
    }
}