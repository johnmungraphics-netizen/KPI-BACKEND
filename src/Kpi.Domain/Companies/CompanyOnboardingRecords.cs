namespace Kpi.Domain.Companies;

public sealed record CompanyRecord(int Id, string Name);

public sealed record DepartmentRecord(int Id, string Name);

public sealed record OnboardedUserRecord(int Id, string Name, string? Email);
