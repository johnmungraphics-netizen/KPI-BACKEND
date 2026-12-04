namespace Kpi.Application.Companies;

public sealed record BulkUserImportResult(int Imported, int Skipped, int Total, IReadOnlyList<BulkUserRowError> Errors);
