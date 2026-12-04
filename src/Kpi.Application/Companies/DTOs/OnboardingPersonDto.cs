using System.Text.Json.Serialization;

namespace Kpi.Application.Companies;

public class OnboardingPersonDto
{
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    [JsonPropertyName("email")]
    public string? Email { get; init; }

    [JsonPropertyName("password")]
    public string? Password { get; init; }

    [JsonPropertyName("payrollNumber")]
    public string? PayrollNumber { get; init; }
}
