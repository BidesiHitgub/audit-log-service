using AuditLog.Api.Model.Request;
using AuditLog.Api.Model.Response;
using AuditLog.Api.Models.RequestModel;
using AuditLog.Api.Models.ResponseModel;

namespace AuditLog.Api.Interface;

public enum ComplianceOutcome { Ok, Invalid }

// Report is set for Ok. Errors is set for Invalid.
public record ComplianceResult(ComplianceOutcome Outcome, ComplianceAccessReport? Report, IReadOnlyList<string>? Errors = null);

public interface IAuditComplianceService
{
    Task<ComplianceResult> GetAccessAsync(string accountId, ComplianceAccessQuery query, CancellationToken ct = default);
}