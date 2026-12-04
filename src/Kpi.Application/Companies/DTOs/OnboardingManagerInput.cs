namespace Kpi.Application.Companies;

public sealed record OnboardingManagerInput : OnboardingPersonInput
{
    public IReadOnlyList<string>? Departments { get; init; }
    public object? ManagerialLevel { get; init; }
}
