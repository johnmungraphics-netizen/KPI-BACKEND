namespace Kpi.Application.Companies;

public sealed record CompanyOnboardingCommand(
    string Name,
    string? Domain,
    int CreatedBy,
    IReadOnlyList<string> Departments,
    IReadOnlyList<HashedOnboardingUser> HrUsers,
    IReadOnlyList<HashedOnboardingManager> Managers,
    IReadOnlyList<HashedOnboardingEmployee> Employees);
