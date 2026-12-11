using AuditLog.Api.Data;
using AuditLog.Api.Interface;
using AuditLog.Api.Interfaces;
using AuditLog.Api.Model.Request;
using AuditLog.Api.Service;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace AuditLog.Tests.Service;

public class AuditReadServiceTests
{
    private static readonly IConfiguration Config = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Limits:DefaultPageSize"] = "50",
            ["Limits:MaxPageSize"] = "100",
            ["Limits:MaxQueryRangeDays"] = "90"
        })
        .Build();

    // Records what the service asked the repository for.
    private sealed class FakeRepository : IAuditReadRepository
    {
        public int Calls;
        public AuditEventFilter? Filter;
        public bool Descending;
        public int Skip;
        public int Take;

        public Task<IReadOnlyList<AuditEvent>> QueryAsync(
            AuditEventFilter filter, bool descending, int skip, int take, CancellationToken ct = default)
        {
            Calls++;
            Filter = filter;
            Descending = descending;
            Skip = skip;
            Take = take;
            return Task.FromResult<IReadOnlyList<AuditEvent>>([]);
        }

        public Task<ChainTip> GetTipAsync(CancellationToken ct = default) =>
    Task.FromResult(new ChainTip());

        public Task<IReadOnlyList<AuditEvent>> GetBatchAsync(
            long afterSequence, long upToSequence, int take, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<AuditEvent>>([]);

        public Task<IReadOnlyList<AuditEvent>> GetForExportAsync(
    string? resourceId, string? actorId, int take, CancellationToken ct = default) =>
    Task.FromResult<IReadOnlyList<AuditEvent>>([]);
    }

    private static async Task<(QueryResult Result, FakeRepository Repo)> Run(AuditEventQuery query)
    {
        var repo = new FakeRepository();
        var result = await new AuditReadService(repo, Config).QueryAsync(query);
        return (result, repo);
    }

    [Fact]
    public async Task Defaults_are_page_1_size_50_ascending()
    {
        var (result, repo) = await Run(new AuditEventQuery());

        Assert.Equal(QueryOutcome.Ok, result.Outcome);
        Assert.Equal(1, result.Page);
        Assert.Equal(50, result.PageSize);
        Assert.False(repo.Descending);
        Assert.Equal(0, repo.Skip);
        Assert.Equal(50, repo.Take);
    }

    [Fact]
    public async Task Page_size_above_the_maximum_is_capped()
    {
        var (result, repo) = await Run(new AuditEventQuery { PageSize = 500 });

        Assert.Equal(100, result.PageSize);
        Assert.Equal(100, repo.Take);
    }

    [Fact]
    public async Task Page_3_with_size_10_skips_20()
    {
        var (_, repo) = await Run(new AuditEventQuery { Page = 3, PageSize = 10 });

        Assert.Equal(20, repo.Skip);
        Assert.Equal(10, repo.Take);
    }

    [Theory]
    [InlineData("desc")]
    [InlineData("DESC")]
    public async Task Order_desc_is_accepted_in_any_case(string order)
    {
        var (_, repo) = await Run(new AuditEventQuery { Order = order });
        Assert.True(repo.Descending);
    }

    [Fact]
    public async Task Unknown_order_is_invalid()
    {
        var (result, repo) = await Run(new AuditEventQuery { Order = "sideways" });

        Assert.Equal(QueryOutcome.Invalid, result.Outcome);
        Assert.Equal(0, repo.Calls);
    }

    [Fact]
    public async Task Page_below_1_is_invalid_and_nothing_is_read()
    {
        var (result, repo) = await Run(new AuditEventQuery { Page = 0 });

        Assert.Equal(QueryOutcome.Invalid, result.Outcome);
        Assert.Contains("page must be 1 or more.", result.Errors!);
        Assert.Equal(0, repo.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task Page_size_below_1_is_invalid(int pageSize)
    {
        var (result, repo) = await Run(new AuditEventQuery { PageSize = pageSize });

        Assert.Equal(QueryOutcome.Invalid, result.Outcome);
        Assert.Contains("pageSize must be 1 or more.", result.Errors!);
        Assert.Equal(0, repo.Calls);
    }

    [Fact]
    public async Task Huge_page_number_is_invalid()
    {
        var (result, _) = await Run(new AuditEventQuery { Page = int.MaxValue });

        Assert.Equal(QueryOutcome.Invalid, result.Outcome);
        Assert.Contains("page is too large.", result.Errors!);
    }

    [Fact]
    public async Task Several_mistakes_are_reported_together()
    {
        var (result, _) = await Run(new AuditEventQuery { Page = 0, PageSize = 0, Order = "x" });
        Assert.Equal(3, result.Errors!.Count);
    }

    [Fact]
    public async Task From_after_to_is_invalid()
    {
        var from = new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc);
        var (result, repo) = await Run(new AuditEventQuery { From = from, To = from.AddDays(-1) });

        Assert.Equal(QueryOutcome.Invalid, result.Outcome);
        Assert.Contains("from must not be after to.", result.Errors!);
        Assert.Equal(0, repo.Calls);
    }

    [Fact]
    public async Task Range_of_exactly_90_days_is_allowed()
    {
        var from = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var (result, _) = await Run(new AuditEventQuery { From = from, To = from.AddDays(90) });
        Assert.Equal(QueryOutcome.Ok, result.Outcome);
    }

    [Fact]
    public async Task Range_of_91_days_is_invalid()
    {
        var from = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var (result, _) = await Run(new AuditEventQuery { From = from, To = from.AddDays(91) });

        Assert.Equal(QueryOutcome.Invalid, result.Outcome);
        Assert.Contains(result.Errors!, e => e.Contains("90 days"));
    }

    [Fact]
    public async Task Only_from_has_no_range_limit()
    {
        var from = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var (result, _) = await Run(new AuditEventQuery { From = from });
        Assert.Equal(QueryOutcome.Ok, result.Outcome);
    }

    [Fact]
    public async Task Time_without_a_zone_is_taken_as_UTC()
    {
        var input = new DateTime(2026, 12, 10, 10, 0, 0, DateTimeKind.Unspecified);
        var (_, repo) = await Run(new AuditEventQuery { From = input });

        Assert.Equal(DateTimeKind.Utc, repo.Filter!.FromUtc!.Value.Kind);
        Assert.Equal(input.Ticks, repo.Filter.FromUtc.Value.Ticks);
    }

    [Fact]
    public async Task Local_time_is_converted_to_UTC()
    {
        var input = new DateTime(2026, 12, 10, 10, 0, 0, DateTimeKind.Local);
        var (_, repo) = await Run(new AuditEventQuery { From = input });

        Assert.Equal(DateTimeKind.Utc, repo.Filter!.FromUtc!.Value.Kind);
        Assert.Equal(input.ToUniversalTime().Ticks, repo.Filter.FromUtc.Value.Ticks);
    }

    [Fact]
    public async Task UTC_time_is_kept_as_it_is()
    {
        var input = new DateTime(2026, 12, 10, 10, 0, 0, DateTimeKind.Utc);
        var (_, repo) = await Run(new AuditEventQuery { To = input });

        Assert.Equal(DateTimeKind.Utc, repo.Filter!.ToUtc!.Value.Kind);
        Assert.Equal(input.Ticks, repo.Filter.ToUtc.Value.Ticks);
    }

    [Fact]
    public async Task Filters_are_passed_to_the_repository()
    {
        var (_, repo) = await Run(new AuditEventQuery
        {
            ActorId = "ravi",
            ResourceType = "CLIENT_ACCOUNT",
            ResourceId = "ACC-1",
            EventType = "USER_LOGIN"
        });

        Assert.Equal("ravi", repo.Filter!.ActorId);
        Assert.Equal("CLIENT_ACCOUNT", repo.Filter.ResourceType);
        Assert.Equal("ACC-1", repo.Filter.ResourceId);
        Assert.Equal("USER_LOGIN", repo.Filter.EventType);
    }

    [Fact]
    public async Task Archived_records_are_hidden_by_default()
    {
        var (_, repo) = await Run(new AuditEventQuery());
        Assert.False(repo.Filter!.IncludeArchived);
    }

    [Fact]
    public async Task Include_archived_is_passed_to_the_repository()
    {
        var (_, repo) = await Run(new AuditEventQuery { IncludeArchived = true });
        Assert.True(repo.Filter!.IncludeArchived);
    }
}