namespace Kpi.Application.Companies;

public sealed record CompanyOnboardingRequest
{
    public string? CompanyName { get; init; }
    public string? Name { get; init; }
    public string? CompanyDomain { get; init; }
    public string? Domain { get; init; }
    public IReadOnlyList<string>? Departments { get; init; }
    public IReadOnlyList<OnboardingPersonInput>? HrUsers { get; init; }
    public IReadOnlyList<OnboardingManagerInput>? Managers { get; init; }
    public IReadOnlyList<OnboardingEmployeeInput>? Employees { get; init; }
    public string? HrEmail { get; init; }
    public string? HrName { get; init; }
    public string? HrPassword { get; init; }
    public string? HrPayrollNumber { get; init; }
}
