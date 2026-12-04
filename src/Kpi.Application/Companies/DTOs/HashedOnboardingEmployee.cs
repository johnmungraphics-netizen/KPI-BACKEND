namespace Kpi.Application.Companies;

public sealed record HashedOnboardingEmployee(
    string? Name,
    string? Email,
    string PasswordHash,
    string? PayrollNumber,
    string? NationalId,
    string? Department,
    string? Position,
    DateOnly? EmploymentDate);
