namespace Kpi.Application.Companies;

public record OnboardingPersonInput
{
    public string? Name { get; init; }
    public string? Email { get; init; }
    public string? Password { get; init; }
    public string? PayrollNumber { get; init; }
}
