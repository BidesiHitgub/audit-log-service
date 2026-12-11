using AuditLog.Api.Controller;
using AuditLog.Api.Controllers;
using AuditLog.Api.Hashing;
using AuditLog.Api.Helper;
using AuditLog.Api.Interface;
using AuditLog.Api.Interfaces;
using AuditLog.Api.Models.RequestModel;
using AuditLog.Api.Models.ResponseModel;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace AuditLog.Tests.Controller;

public class AuditExportControllerTests
{
    private sealed class FakeExportService(ExportResult result) : IAuditExportService
    {
        public Task<ExportResult> ExportAsync(ExportQuery query, CancellationToken ct = default) =>
            Task.FromResult(result);
    }

    private static Task<IActionResult> Call(ExportResult result) =>
        new AuditExportController(new FakeExportService(result)).Get(new ExportQuery(), CancellationToken.None);

    private static ExportBundle EmptyBundle() => new(
        CommonConstants.ExportFormat,
        "2030-01-02T03:04:05.000000Z",
        new ExportScope("resourceId", "ACC-1"),
        0,
        [],
        new string('a', 64));

    [Fact]
    public async Task Ok_returns_200_with_the_bundle()
    {
        var bundle = EmptyBundle();

        var result = await Call(new ExportResult(ExportOutcome.Ok, bundle));

        Assert.Same(bundle, Assert.IsType<OkObjectResult>(result).Value);
    }

    [Fact]
    public async Task Invalid_returns_400_with_the_errors()
    {
        var result = await Call(new ExportResult(ExportOutcome.Invalid, null, ["Send resourceId or actorId."]));

        var bad = Assert.IsType<BadRequestObjectResult>(result);
        var problem = Assert.IsType<ProblemDetails>(bad.Value);
        var errors = Assert.IsAssignableFrom<IEnumerable<string>>(problem.Extensions["errors"]);
        Assert.Equal(["Send resourceId or actorId."], errors);
    }
}