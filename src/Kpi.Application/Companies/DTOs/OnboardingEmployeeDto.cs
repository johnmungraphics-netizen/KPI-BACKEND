using System.Text.Json.Serialization;

namespace Kpi.Application.Companies;

public sealed class OnboardingEmployeeDto
{
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    [JsonPropertyName("email")]
    public string? Email { get; init; }

    [JsonPropertyName("payrollNumber")]
    public string? PayrollNumber { get; init; }

    [JsonPropertyName("nationalId")]
    public string? NationalId { get; init; }

    [JsonPropertyName("department")]
    public string? Department { get; init; }

    [JsonPropertyName("position")]
    public string? Position { get; init; }

    [JsonPropertyName("employmentDate")]
    public string? EmploymentDate { get; init; }
}
