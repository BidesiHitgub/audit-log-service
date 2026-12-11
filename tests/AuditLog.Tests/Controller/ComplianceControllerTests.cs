using AuditLog.Api.Controller;
using AuditLog.Api.Controllers;
using AuditLog.Api.Interface;
using AuditLog.Api.Interfaces;
using AuditLog.Api.Model.Request;
using AuditLog.Api.Model.Response;
using AuditLog.Api.Models.RequestModel;
using AuditLog.Api.Models.ResponseModel;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace AuditLog.Tests.Controller;

public class ComplianceControllerTests
{
    private sealed class FakeComplianceService(ComplianceResult result) : IAuditComplianceService
    {
        public string? AccountId;

        public Task<ComplianceResult> GetAccessAsync(
            string accountId, ComplianceAccessQuery query, CancellationToken ct = default)
        {
            AccountId = accountId;
            return Task.FromResult(result);
        }
    }

    private static ComplianceAccessReport EmptyReport() => new(
        "ACC-1",
        new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc),
        1, 50, []);

    private static Task<IActionResult> Call(FakeComplianceService service) =>
        new ComplianceController(service).Get("ACC-1", new ComplianceAccessQuery(), CancellationToken.None);

    [Fact]
    public async Task Ok_returns_200_with_the_report()
    {
        var report = EmptyReport();

        var result = await Call(new FakeComplianceService(new ComplianceResult(ComplianceOutcome.Ok, report)));

        Assert.Same(report, Assert.IsType<OkObjectResult>(result).Value);
    }

    [Fact]
    public async Task Invalid_returns_400_with_the_errors()
    {
        var service = new FakeComplianceService(
            new ComplianceResult(ComplianceOutcome.Invalid, null, ["from is required."]));

        var result = await Call(service);

        var bad = Assert.IsType<BadRequestObjectResult>(result);
        var problem = Assert.IsType<ProblemDetails>(bad.Value);
        var errors = Assert.IsAssignableFrom<IEnumerable<string>>(problem.Extensions["errors"]);
        Assert.Equal(["from is required."], errors);
    }

    [Fact]
    public async Task The_account_id_from_the_route_is_passed_to_the_service()
    {
        var service = new FakeComplianceService(new ComplianceResult(ComplianceOutcome.Ok, EmptyReport()));

        await Call(service);

        Assert.Equal("ACC-1", service.AccountId);
    }
}