using AuditLog.Api.Controllers;
using AuditLog.Api.Interfaces;
using AuditLog.Api.Model.Request;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace AuditLog.Tests.Controller;

public class AuditRedactionControllerTests
{
    private sealed class FakeRedactionService(RedactionResult result) : IAuditRedactionService
    {
        public Task<RedactionResult> RedactAsync(RedactRequest request, CancellationToken ct = default) =>
            Task.FromResult(result);
    }

    private static Task<IActionResult> Call(RedactionResult result) =>
        new AuditRedactionController(new FakeRedactionService(result))
            .Redact(new RedactRequest { Sequence = 1, FieldPath = "account.number" }, CancellationToken.None);

    [Fact]
    public async Task Redacted_returns_200() =>
        Assert.IsType<OkObjectResult>(await Call(new RedactionResult(RedactionOutcome.Redacted)));

    [Fact]
    public async Task Already_redacted_returns_200() =>
        Assert.IsType<OkObjectResult>(await Call(new RedactionResult(RedactionOutcome.AlreadyRedacted)));

    [Fact]
    public async Task Not_found_returns_404() =>
        Assert.IsType<NotFoundObjectResult>(await Call(new RedactionResult(RedactionOutcome.NotFound)));

    [Fact]
    public async Task Invalid_returns_400_with_the_errors()
    {
        var result = await Call(new RedactionResult(RedactionOutcome.Invalid, ["sequence is required."]));

        var bad = Assert.IsType<BadRequestObjectResult>(result);
        var problem = Assert.IsType<ProblemDetails>(bad.Value);
        var errors = Assert.IsAssignableFrom<IEnumerable<string>>(problem.Extensions["errors"]);
        Assert.Equal(["sequence is required."], errors);
    }
}