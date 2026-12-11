using AuditLog.Api.Models.RequestModel;
using AuditLog.Api.Models.ResponseModel;

namespace AuditLog.Api.Interface;

public enum ExportOutcome { Ok, Invalid }

// Bundle is set for Ok. Errors is set for Invalid.
public record ExportResult(ExportOutcome Outcome, ExportBundle? Bundle, IReadOnlyList<string>? Errors = null);

public interface IAuditExportService
{
    Task<ExportResult> ExportAsync(ExportQuery query, CancellationToken ct = default);
}