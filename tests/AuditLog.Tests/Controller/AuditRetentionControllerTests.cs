using AuditLog.Api.Controllers;
using AuditLog.Api.Interface;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace AuditLog.Tests.Controller;

public class AuditRetentionControllerTests
{
    private sealed class FakeRetentionService(RetentionResult result) : IAuditRetentionService
    {
        public Task<RetentionResult> RunAsync(CancellationToken ct = default) => Task.FromResult(result);
    }

    [Fact]
    public async Task Run_returns_200_with_the_result()
    {
        var expected = new RetentionResult(7, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        var result = await new AuditRetentionController(new FakeRetentionService(expected)).Run(CancellationToken.None);

        Assert.Equal(expected, Assert.IsType<OkObjectResult>(result).Value);
    }
}