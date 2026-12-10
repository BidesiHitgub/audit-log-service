using AuditLog.Api.Controllers;
using AuditLog.Api.Data;
using AuditLog.Api.Helper;
using AuditLog.Api.Interface;
using AuditLog.Api.Model.Request;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Text;

namespace AuditLog.Tests.Controller;

public class AuditEventsControllerTests
{
    private sealed class FakeWriteService(WriteResult result) : IAuditWriteService
    {
        public Task<WriteResult> WriteAsync(string idempotencyKey, CreateAuditEventRequest request,
                                            CancellationToken ct = default) => Task.FromResult(result);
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

    private static Task<IActionResult> Call(WriteResult result)
    {
        var http = new DefaultHttpContext();
        http.Items[CommonConstants.IdempotencyKeyItem] = "k1";   // normally set by the filter

        var controller = new AuditEventsController(new FakeWriteService(result))
        {
            ControllerContext = new ControllerContext { HttpContext = http }
        };
        return controller.Create(new CreateAuditEventRequest(), CancellationToken.None);
    }

    [Fact]
    public async Task Created_returns_201() =>
        Assert.Equal(201, Assert.IsType<ObjectResult>(
            await Call(new WriteResult(WriteOutcome.Created, Sample()))).StatusCode);

    [Fact]
    public async Task Duplicate_returns_200() =>
        Assert.IsType<OkObjectResult>(
            await Call(new WriteResult(WriteOutcome.Duplicate, Sample())));

    [Fact]
    public async Task Conflict_returns_409() =>
        Assert.IsType<ConflictObjectResult>(
            await Call(new WriteResult(WriteOutcome.Conflict, null)));

    [Fact]
    public async Task Invalid_returns_400() =>
        Assert.IsType<BadRequestObjectResult>(
            await Call(new WriteResult(WriteOutcome.Invalid, null, ["payload must be a JSON object."])));
}
