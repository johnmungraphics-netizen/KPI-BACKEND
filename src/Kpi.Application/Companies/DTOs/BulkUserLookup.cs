namespace Kpi.Application.Companies;

public sealed record BulkUserLookup(
    IReadOnlySet<string> ExistingEmails,
    IReadOnlySet<string> ExistingPayrollNumbers,
    IReadOnlySet<string> ExistingNationalIds,
    IReadOnlySet<int> ValidRoleIds,
    IReadOnlyDictionary<string, int> DepartmentIds,
    IReadOnlyDictionary<string, int> ManagerIds);
