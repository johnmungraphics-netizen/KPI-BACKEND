namespace Kpi.Application.Companies;

public sealed record BulkUserToImport(
    int RowNumber,
    string Name,
    string Email,
    string PayrollNumber,
    string? NationalId,
    string? Position,
    int? DepartmentId,
    int? ManagerId,
    DateOnly? EmploymentDate,
    string PasswordHash,
    int RoleId);
