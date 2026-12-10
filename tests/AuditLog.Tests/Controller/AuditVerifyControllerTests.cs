using AuditLog.Api.Controllers;
using AuditLog.Api.Interfaces;
using AuditLog.Api.Model.Request;
using AuditLog.Api.Verification;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace AuditLog.Tests.Controllers;

public class AuditVerifyControllerTests
{
    private sealed class FakeReadService(VerifyResult result) : IAuditReadService
    {
        public Task<QueryResult> QueryAsync(AuditEventQuery query, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<VerifyResult> VerifyAsync(CancellationToken ct = default) => Task.FromResult(result);
    }

    private static Task<IActionResult> Call(VerifyResult result) =>
        new AuditVerifyController(new FakeReadService(result)).Get(CancellationToken.None);

    [Fact]
    public async Task Intact_chain_returns_200_with_the_result()
    {
        var expected = new VerifyResult(true, 10, null);

        var ok = Assert.IsType<OkObjectResult>(await Call(expected));

        Assert.Equal(expected, ok.Value);
    }

    [Fact]
    public async Task Broken_chain_also_returns_200_and_says_where()
    {
        var expected = new VerifyResult(false, 2,
            new VerifyViolation(3, ViolationType.ContentHashMismatch));

        var ok = Assert.IsType<OkObjectResult>(await Call(expected));

        var body = Assert.IsType<VerifyResult>(ok.Value);
        Assert.False(body.Intact);
        Assert.Equal(3, body.FirstViolation!.Sequence);
    }
}