namespace Kpi.Application.Companies;

public sealed record SpreadsheetRow(int RowNumber, IReadOnlyDictionary<string, string?> Values);
