using Kpi.Domain.Companies;

namespace Kpi.Application.Companies;

public sealed record CompanyOnboardingResult(
    int CompanyId,
    CompanyRecord Company,
    IReadOnlyList<DepartmentRecord> Departments,
    IReadOnlyList<OnboardedUserRecord> HrUsers,
    IReadOnlyList<OnboardedUserRecord> Managers,
    IReadOnlyList<OnboardedUserRecord> Employees);
