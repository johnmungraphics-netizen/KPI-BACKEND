namespace Kpi.Application.Companies;

public sealed record BulkUserRowError(int RowNumber, IReadOnlyList<string> Errors);
