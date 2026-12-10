using AuditLog.Api.Filter;
using AuditLog.Api.Helper;
using AuditLog.Api.Interfaces;
using AuditLog.Api.Model.Request;
using AuditLog.Api.Model.Response;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace AuditLog.Api.Controllers
{
    [Route("audit/events")]
    [ApiController]
    public class AuditEventsQueryController(IAuditReadService readService) : ControllerBase
    {
        // A reader key or a writer key can read.
        [HttpGet]
        [RequireApiKey(ApiRole.Reader)]
        public async Task<IActionResult> Get([FromQuery] AuditEventQuery query, CancellationToken ct)
        {
            var result = await readService.QueryAsync(query, ct);

            if (result.Outcome == QueryOutcome.Invalid)
            {
                var problem = new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "The request is not valid."
                };
                problem.Extensions["errors"] = result.Errors;
                return BadRequest(problem);
            }

            var items = result.Items!.Select(AuditEventResponse.From).ToList();
            return Ok(new PagedResponse<AuditEventResponse>(items, result.Page, result.PageSize));
        }
    }
}
