using AuditLog.Api.Controllers;
using AuditLog.Api.Data;
using AuditLog.Api.Helper;
using AuditLog.Api.Interfaces;
using AuditLog.Api.Model.Request;
using AuditLog.Api.Model.Response;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Text;

namespace AuditLog.Tests.Controller;

public class AuditEventsQueryControllerTests
{
    private sealed class FakeReadService(QueryResult result) : IAuditReadService
    {
        public Task<QueryResult> QueryAsync(AuditEventQuery query, CancellationToken ct = default) =>
            Task.FromResult(result);

        public Task<VerifyResult> VerifyAsync(CancellationToken ct = default) =>
    throw new NotSupportedException();
    }

    private static AuditEvent Sample() => new()
    {
        Sequence = 1,
        IdempotencyKey = "k1",
        EventType = "USER_LOGIN",
        ActorId = "ravi",
        ResourceType = "CLIENT_ACCOUNT",
        ResourceId = "ACC-123",
        Payload = "{}",
        CreatedAt = new DateTime(2026, 12, 10, 10, 0, 0, DateTimeKind.Utc),
        ContentHash = "c",
        PreviousHash = CommonConstants.Genesis,
        RecordHash = "r"
    };

    private static Task<IActionResult> Call(QueryResult result) =>
        new AuditEventsQueryController(new FakeReadService(result)).Get(new AuditEventQuery(), CancellationToken.None);

    [Fact]
    public async Task Ok_returns_200_with_the_page()
    {
        var result = await Call(new QueryResult(QueryOutcome.Ok, [Sample()], 1, 50));

        var ok = Assert.IsType<OkObjectResult>(result);
        var body = Assert.IsType<PagedResponse<AuditEventResponse>>(ok.Value);
        Assert.Single(body.Items);
        Assert.Equal(1, body.Page);
        Assert.Equal(50, body.PageSize);
    }

    [Fact]
    public async Task Ok_with_no_records_returns_200_and_an_empty_list()
    {
        var result = await Call(new QueryResult(QueryOutcome.Ok, [], 1, 50));

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Empty(Assert.IsType<PagedResponse<AuditEventResponse>>(ok.Value).Items);
    }

    [Fact]
    public async Task Invalid_returns_400() =>
        Assert.IsType<BadRequestObjectResult>(
            await Call(new QueryResult(QueryOutcome.Invalid, null, 1, 50, ["page must be 1 or more."])));
}
