using AuditLog.Api.Filter;
using AuditLog.Api.Helper;
using AuditLog.Api.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace AuditLog.Api.Controllers;

[ApiController]
[Route("audit/verify")]
public class AuditVerifyController(IAuditReadService readService) : ControllerBase
{
    // 200 means the check ran. Whether the chain is intact is in the body.
    [HttpGet]
    [RequireApiKey(ApiRole.Reader)]
    public async Task<IActionResult> Get(CancellationToken ct) =>
        Ok(await readService.VerifyAsync(ct));
}