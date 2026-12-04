using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kpi.Application.Companies;

public sealed class OnboardingManagerDto : OnboardingPersonDto
{
    [JsonPropertyName("departments")]
    public List<string>? Departments { get; init; }

    [JsonPropertyName("managerial_level")]
    public JsonElement? ManagerialLevel { get; init; }
}
