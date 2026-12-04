namespace Kpi.Application.Companies;

public sealed record HashedOnboardingUser(
    string? Name,
    string? Email,
    string PasswordHash,
    string? PayrollNumber);
