using System.Text.Json.Serialization;

namespace Kpi.Application.Companies;

public sealed class CompanyOnboardingRequestDto
{
    [JsonPropertyName("companyName")]
    public string? CompanyName { get; init; }

    [JsonPropertyName("name")]
    public string? Name { get; init; }

    [JsonPropertyName("companyDomain")]
    public string? CompanyDomain { get; init; }

    [JsonPropertyName("domain")]
    public string? Domain { get; init; }

    [JsonPropertyName("departments")]
    public List<string>? Departments { get; init; }

    [JsonPropertyName("hrUsers")]
    public List<OnboardingPersonDto>? HrUsers { get; init; }

    [JsonPropertyName("managers")]
    public List<OnboardingManagerDto>? Managers { get; init; }

    [JsonPropertyName("employees")]
    public List<OnboardingEmployeeDto>? Employees { get; init; }

    [JsonPropertyName("hrEmail")]
    public string? HrEmail { get; init; }

    [JsonPropertyName("hrName")]
    public string? HrName { get; init; }

    [JsonPropertyName("hrPassword")]
    public string? HrPassword { get; init; }

    [JsonPropertyName("hrPayrollNumber")]
    public string? HrPayrollNumber { get; init; }
}
