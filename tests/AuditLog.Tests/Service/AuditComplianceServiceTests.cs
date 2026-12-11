using AuditLog.Api.Data;
using AuditLog.Api.Hashing;
using AuditLog.Api.Helper;
using AuditLog.Api.Interface;
using AuditLog.Api.Interfaces;
using AuditLog.Api.Model.Request;
using AuditLog.Api.Models.RequestModel;
using AuditLog.Api.Service;
using AuditLog.Api.Services;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace AuditLog.Tests.Service;

public class AuditComplianceServiceTests
{
    private static readonly DateTime From = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static IConfiguration Build(int? maxRangeDays = 1095)
    {
        var values = new Dictionary<string, string?>
        {
            ["Limits:DefaultPageSize"] = "50",
            ["Limits:MaxPageSize"] = "100"
        };
        if (maxRangeDays is not null) values["Compliance:MaxRangeDays"] = maxRangeDays.ToString();
        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    // Records what the service asked the repository for, and returns the rows that it was given.
    private sealed class FakeRepository(IReadOnlyList<AuditEvent>? rows = null) : IAuditReadRepository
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
            return Task.FromResult(rows ?? []);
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

    private static ComplianceAccessQuery Valid() => new() { From = From, To = From.AddDays(30) };

    private static async Task<(ComplianceResult Result, FakeRepository Repo)> Run(
        string accountId, ComplianceAccessQuery query, IConfiguration? config = null, FakeRepository? repo = null)
    {
        repo ??= new FakeRepository();
        var result = await new AuditComplianceService(repo, config ?? Build()).GetAccessAsync(accountId, query);
        return (result, repo);
    }

    private static AuditEvent Row(long sequence, string actor, DateTime? archivedAt = null) => new()
    {
        Sequence = sequence,
        IdempotencyKey = $"k{sequence}",
        EventType = "ACCOUNT_VIEWED",
        ActorId = actor,
        ResourceType = "CLIENT_ACCOUNT",
        ResourceId = "ACC-1",
        Payload = """{"account":{"number":"sha256:abc"}}""",
        CreatedAt = From.AddDays(sequence),
        ContentHash = "c",
        PreviousHash = CommonConstants.Genesis,
        RecordHash = "r",
        ArchivedAt = archivedAt
    };

    // ---- what is asked from the repository ----

    [Fact]
    public async Task Every_event_on_the_account_counts_and_archived_records_are_included()
    {
        var (result, repo) = await Run("ACC-1", Valid());

        Assert.Equal(ComplianceOutcome.Ok, result.Outcome);
        Assert.Equal(CommonConstants.ClientAccountResourceType, repo.Filter!.ResourceType);
        Assert.Equal("ACC-1", repo.Filter.ResourceId);
        Assert.Null(repo.Filter.EventType);   // no fixed list of event types
        Assert.Null(repo.Filter.ActorId);
        Assert.True(repo.Filter.IncludeArchived);
    }

    [Fact]
    public async Task The_time_range_is_passed_on()
    {
        var query = Valid();
        var (_, repo) = await Run("ACC-1", query);

        Assert.Equal(query.From, repo.Filter!.FromUtc);
        Assert.Equal(query.To, repo.Filter.ToUtc);
    }

    [Fact]
    public async Task Defaults_are_page_1_size_50_in_the_order_of_writing()
    {
        var (result, repo) = await Run("ACC-1", Valid());

        Assert.Equal(1, result.Report!.Page);
        Assert.Equal(50, result.Report.PageSize);
        Assert.False(repo.Descending);
        Assert.Equal(0, repo.Skip);
        Assert.Equal(50, repo.Take);
    }

    [Fact]
    public async Task Page_size_above_the_maximum_is_capped()
    {
        var query = Valid();
        query.PageSize = 500;

        var (result, repo) = await Run("ACC-1", query);

        Assert.Equal(100, result.Report!.PageSize);
        Assert.Equal(100, repo.Take);
    }

    [Fact]
    public async Task Page_3_with_size_10_skips_20()
    {
        var query = Valid();
        query.Page = 3;
        query.PageSize = 10;

        var (_, repo) = await Run("ACC-1", query);

        Assert.Equal(20, repo.Skip);
        Assert.Equal(10, repo.Take);
    }

    // ---- the report ----

    [Fact]
    public async Task The_report_names_the_account_and_the_period()
    {
        var query = Valid();

        var (result, _) = await Run("ACC-1", query);

        Assert.Equal("ACC-1", result.Report!.AccountId);
        Assert.Equal(query.From, result.Report.From);
        Assert.Equal(query.To, result.Report.To);
    }

    [Fact]
    public async Task Entries_show_who_when_and_what_and_the_archive_time_but_no_payload()
    {
        var archivedAt = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        var repo = new FakeRepository([Row(1, "ravi"), Row(2, "priya", archivedAt)]);

        var (result, _) = await Run("ACC-1", Valid(), repo: repo);

        var entries = result.Report!.Entries;
        Assert.Equal(2, entries.Count);

        Assert.Equal(1, entries[0].Sequence);
        Assert.Equal("ravi", entries[0].ActorId);
        Assert.Equal("ACCOUNT_VIEWED", entries[0].EventType);
        Assert.Equal("ACC-1", entries[0].ResourceId);
        Assert.Equal(From.AddDays(1), entries[0].CreatedAt);
        Assert.Null(entries[0].ArchivedAt);

        Assert.Equal(archivedAt, entries[1].ArchivedAt);

        // The report type has no payload field, so a regulator never gets even a commitment.
        Assert.DoesNotContain(
            typeof(AuditLog.Api.Model.Response.ComplianceAccessEntry).GetProperties(),
            p => p.Name == "Payload");
    }

    [Fact]
    public async Task An_account_with_no_events_gives_an_empty_report()
    {
        var (result, _) = await Run("NOPE", Valid());

        Assert.Equal(ComplianceOutcome.Ok, result.Outcome);
        Assert.Empty(result.Report!.Entries);
    }

    // ---- from and to ----

    [Fact]
    public async Task From_and_to_are_both_required()
    {
        var (result, repo) = await Run("ACC-1", new ComplianceAccessQuery());

        Assert.Equal(ComplianceOutcome.Invalid, result.Outcome);
        Assert.Contains("from is required.", result.Errors!);
        Assert.Contains("to is required.", result.Errors!);
        Assert.Equal(0, repo.Calls);
    }

    [Fact]
    public async Task Only_from_is_not_enough()
    {
        var (result, _) = await Run("ACC-1", new ComplianceAccessQuery { From = From });

        Assert.Equal(ComplianceOutcome.Invalid, result.Outcome);
        Assert.Contains("to is required.", result.Errors!);
        Assert.DoesNotContain("from is required.", result.Errors!);
    }

    [Fact]
    public async Task Only_to_is_not_enough()
    {
        var (result, _) = await Run("ACC-1", new ComplianceAccessQuery { To = From });

        Assert.Equal(ComplianceOutcome.Invalid, result.Outcome);
        Assert.Contains("from is required.", result.Errors!);
    }

    [Fact]
    public async Task From_after_to_is_invalid_and_nothing_is_read()
    {
        var (result, repo) = await Run("ACC-1", new ComplianceAccessQuery { From = From.AddDays(1), To = From });

        Assert.Equal(ComplianceOutcome.Invalid, result.Outcome);
        Assert.Contains("from must not be after to.", result.Errors!);
        Assert.Equal(0, repo.Calls);
    }

    [Fact]
    public async Task From_equal_to_to_is_allowed()
    {
        var (result, _) = await Run("ACC-1", new ComplianceAccessQuery { From = From, To = From });

        Assert.Equal(ComplianceOutcome.Ok, result.Outcome);
    }

    [Fact]
    public async Task A_range_of_exactly_the_limit_is_allowed()
    {
        var (result, _) = await Run("ACC-1", new ComplianceAccessQuery { From = From, To = From.AddDays(1095) });

        Assert.Equal(ComplianceOutcome.Ok, result.Outcome);
    }

    [Fact]
    public async Task A_range_longer_than_the_limit_is_invalid()
    {
        var (result, repo) = await Run("ACC-1", new ComplianceAccessQuery { From = From, To = From.AddDays(1096) });

        Assert.Equal(ComplianceOutcome.Invalid, result.Outcome);
        Assert.Contains(result.Errors!, e => e.Contains("1095 days"));
        Assert.Equal(0, repo.Calls);
    }

    [Fact]
    public async Task The_limit_comes_from_the_configuration()
    {
        var query = new ComplianceAccessQuery { From = From, To = From.AddDays(31) };

        Assert.Equal(ComplianceOutcome.Invalid, (await Run("ACC-1", query, Build(30))).Result.Outcome);
        Assert.Equal(ComplianceOutcome.Ok, (await Run("ACC-1", query, Build(31))).Result.Outcome);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public async Task A_missing_or_invalid_limit_is_an_error(int? days) =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => Run("ACC-1", Valid(), Build(days)));

    // ---- time zones ----

    [Fact]
    public async Task A_time_without_a_zone_is_taken_as_UTC()
    {
        var input = new DateTime(2026, 12, 10, 10, 0, 0, DateTimeKind.Unspecified);

        var (_, repo) = await Run("ACC-1", new ComplianceAccessQuery { From = input, To = input.AddDays(1) });

        Assert.Equal(DateTimeKind.Utc, repo.Filter!.FromUtc!.Value.Kind);
        Assert.Equal(input.Ticks, repo.Filter.FromUtc.Value.Ticks);
        Assert.Equal(DateTimeKind.Utc, repo.Filter.ToUtc!.Value.Kind);
    }

    [Fact]
    public async Task A_local_time_is_converted_to_UTC()
    {
        var input = new DateTime(2026, 12, 10, 10, 0, 0, DateTimeKind.Local);

        var (_, repo) = await Run("ACC-1", new ComplianceAccessQuery { From = input, To = input.AddDays(1) });

        Assert.Equal(DateTimeKind.Utc, repo.Filter!.FromUtc!.Value.Kind);
        Assert.Equal(input.ToUniversalTime().Ticks, repo.Filter.FromUtc.Value.Ticks);
    }

    // ---- the other parameters ----

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_blank_account_id_is_invalid(string accountId)
    {
        var (result, repo) = await Run(accountId, Valid());

        Assert.Equal(ComplianceOutcome.Invalid, result.Outcome);
        Assert.Contains("accountId is required.", result.Errors!);
        Assert.Equal(0, repo.Calls);
    }

    [Fact]
    public async Task Page_below_1_is_invalid()
    {
        var query = Valid();
        query.Page = 0;

        var (result, repo) = await Run("ACC-1", query);

        Assert.Equal(ComplianceOutcome.Invalid, result.Outcome);
        Assert.Contains("page must be 1 or more.", result.Errors!);
        Assert.Equal(0, repo.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task Page_size_below_1_is_invalid(int pageSize)
    {
        var query = Valid();
        query.PageSize = pageSize;

        var (result, _) = await Run("ACC-1", query);

        Assert.Equal(ComplianceOutcome.Invalid, result.Outcome);
        Assert.Contains("pageSize must be 1 or more.", result.Errors!);
    }

    [Fact]
    public async Task A_huge_page_number_is_invalid()
    {
        var query = Valid();
        query.Page = int.MaxValue;

        var (result, _) = await Run("ACC-1", query);

        Assert.Equal(ComplianceOutcome.Invalid, result.Outcome);
        Assert.Contains("page is too large.", result.Errors!);
    }

    [Fact]
    public async Task Several_mistakes_are_reported_together()
    {
        var (result, _) = await Run("ACC-1", new ComplianceAccessQuery { Page = 0, PageSize = 0 });

        // from, to, page and pageSize
        Assert.Equal(4, result.Errors!.Count);
    }
}