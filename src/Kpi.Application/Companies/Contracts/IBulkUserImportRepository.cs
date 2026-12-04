namespace Kpi.Application.Companies;

public interface IBulkUserImportRepository
{
    Task<BulkUserLookup> GetLookupAsync(
        int companyId,
        IReadOnlyList<string> emails,
        IReadOnlyList<string> payrollNumbers,
        IReadOnlyList<string> nationalIds,
        IReadOnlyList<string> departmentNames,
        IReadOnlyList<string> managerEmails,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<BulkUserRowError>> InsertUsersAsync(
        int companyId,
        IReadOnlyList<BulkUserToImport> users,
        CancellationToken cancellationToken);
}
