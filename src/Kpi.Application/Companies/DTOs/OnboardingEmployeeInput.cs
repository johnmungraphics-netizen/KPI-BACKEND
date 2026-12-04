namespace Kpi.Application.Companies;

public sealed record OnboardingEmployeeInput
{
    public string? Name { get; init; }
    public string? Email { get; init; }
    public string? PayrollNumber { get; init; }
    public string? NationalId { get; init; }
    public string? Department { get; init; }
    public string? Position { get; init; }
    public string? EmploymentDate { get; init; }
}
