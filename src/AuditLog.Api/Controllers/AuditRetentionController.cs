using AuditLog.Api.Filter;
using AuditLog.Api.Helper;
using AuditLog.Api.Interface;
using Microsoft.AspNetCore.Mvc;

namespace AuditLog.Api.Controllers;

[ApiController]
[Route("audit/retention")]
public class AuditRetentionController(IAuditRetentionService retentionService) : ControllerBase
{
    // Only the admin key can archive. Archiving hides old records from queries, it does not delete them.
    [HttpPost("run")]
    [RequireApiKey(ApiRole.Admin)]
    public async Task<IActionResult> Run(CancellationToken ct) =>
        Ok(await retentionService.RunAsync(ct));
}