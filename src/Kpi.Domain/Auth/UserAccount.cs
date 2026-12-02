namespace Kpi.Domain.Auth;

public sealed record UserAccount(
    int Id,
    string Name,
    string? Email,
    string PayrollNumber,
    string? NationalId,
    string? Position,
    DateTime? EmploymentDate,
    int? ManagerId,
    int? DepartmentId,
    int CompanyId,
    string? Signature,
    string? PasswordHash,
    bool PasswordChangeRequired,
    int RoleId,
    string Role,
    int? PermissionLevel,
    bool IsActive,
    int? ManagerialLevel,
    string? ManagerialDepartmentsJson);

public sealed record CompanyAccount(
    int Id,
    string Name,
    string? Domain,
    string? LogoUrl,
    bool IsPrimary);

public sealed record AuthenticatedAccount(
    int Id,
    string Name,
    string? Email,
    string? PayrollNumber,
    int? DepartmentId,
    string? Position,
    int CompanyId,
    int RoleId,
    string Role,
    bool IsActive,
    bool IsDeleted);

public sealed record UserProfile(
    int Id,
    string Name,
    string? Email,
    string Role,
    int RoleId,
    string PayrollNumber,
    string? NationalId,
    string? PhoneNumber,
    int? DepartmentId,
    string? Position,
    DateTime? EmploymentDate,
    int? ManagerId,
    int CompanyId,
    string? Signature,
    bool PasswordChangeRequired,
    int? IsPrimary,
    int? ManagerialLevel,
    int? EmployeeManagerialLevel,
    string? ManagerialDepartmentsJson,
    string? AssignedManagerName);
