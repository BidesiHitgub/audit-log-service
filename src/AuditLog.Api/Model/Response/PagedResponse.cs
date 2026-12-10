namespace AuditLog.Api.Model.Response;

public record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize);
