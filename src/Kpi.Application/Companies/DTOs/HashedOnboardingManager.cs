namespace Kpi.Application.Companies;

public sealed record HashedOnboardingManager(
    string? Name,
    string? Email,
    string PasswordHash,
    string? PayrollNumber,
    IReadOnlyList<string> Departments,
    int ManagerialLevel);
