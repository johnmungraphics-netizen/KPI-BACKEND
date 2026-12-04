namespace Kpi.Application.Auth;

public sealed class ProfileUpdate
{
    public string? Signature { get; init; }
    public bool SignatureWasSet { get; init; }
    public string? Name { get; init; }
    public string? Email { get; init; }
    public int? DepartmentId { get; init; }
    public bool DepartmentIdWasSet { get; init; }
    public string? Position { get; init; }
    public bool PositionWasSet { get; init; }
    public string? NationalId { get; init; }
    public bool NationalIdWasSet { get; init; }
    public string? PhoneNumber { get; init; }
    public bool PhoneNumberWasSet { get; init; }
    public string? PayrollNumber { get; init; }
}
