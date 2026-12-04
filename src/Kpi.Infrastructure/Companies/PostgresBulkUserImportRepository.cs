using Dapper;
using Kpi.Application.Companies;
using Npgsql;

namespace Kpi.Infrastructure.Companies;

public sealed class PostgresBulkUserImportRepository(NpgsqlDataSource dataSource) : IBulkUserImportRepository
{
    public async Task<BulkUserLookup> GetLookupAsync(
        int companyId,
        IReadOnlyList<string> emails,
        IReadOnlyList<string> payrollNumbers,
        IReadOnlyList<string> nationalIds,
        IReadOnlyList<string> departmentNames,
        IReadOnlyList<string> managerEmails,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);

        var existingEmails = emails.Count == 0
            ? new HashSet<string>(StringComparer.Ordinal)
            : (await connection.QueryAsync<string>(new CommandDefinition(
                "SELECT email FROM users WHERE email = ANY(@emails) AND is_deleted = 0",
                new { emails },
                cancellationToken: cancellationToken))).ToHashSet(StringComparer.Ordinal);

        var existingPayrolls = payrollNumbers.Count == 0
            ? new HashSet<string>(StringComparer.Ordinal)
            : (await connection.QueryAsync<string>(new CommandDefinition(
                """
                SELECT payroll_number FROM users
                WHERE payroll_number = ANY(@payrollNumbers)
                  AND company_id = @companyId AND is_deleted = 0
                """,
                new { payrollNumbers, companyId },
                cancellationToken: cancellationToken))).ToHashSet(StringComparer.Ordinal);

        var existingNationalIds = nationalIds.Count == 0
            ? new HashSet<string>(StringComparer.Ordinal)
            : (await connection.QueryAsync<string>(new CommandDefinition(
                """
                SELECT national_id FROM users
                WHERE national_id = ANY(@nationalIds)
                  AND company_id = @companyId AND is_deleted = 0
                """,
                new { nationalIds, companyId },
                cancellationToken: cancellationToken))).ToHashSet(StringComparer.Ordinal);

        var validRoleIds = (await connection.QueryAsync<int>(new CommandDefinition(
            "SELECT id FROM roles",
            cancellationToken: cancellationToken))).ToHashSet();

        var departmentIds = departmentNames.Count == 0
            ? new Dictionary<string, int>(StringComparer.Ordinal)
            : (await connection.QueryAsync<IdNameRow>(new CommandDefinition(
                """
                SELECT id, LOWER(name) AS name FROM departments
                WHERE LOWER(name) = ANY(@departmentNames)
                  AND company_id = @companyId AND is_deleted = 0
                """,
                new { departmentNames = departmentNames.Select(name => name.ToLowerInvariant()).ToArray(), companyId },
                cancellationToken: cancellationToken)))
                .GroupBy(row => row.Name, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.First().Id, StringComparer.Ordinal);

        var managerIds = managerEmails.Count == 0
            ? new Dictionary<string, int>(StringComparer.Ordinal)
            : (await connection.QueryAsync<IdNameRow>(new CommandDefinition(
                """
                SELECT id, LOWER(email) AS name FROM users
                WHERE LOWER(email) = ANY(@managerEmails)
                  AND company_id = @companyId AND is_deleted = 0
                """,
                new { managerEmails = managerEmails.Select(email => email.ToLowerInvariant()).ToArray(), companyId },
                cancellationToken: cancellationToken)))
                .GroupBy(row => row.Name, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.First().Id, StringComparer.Ordinal);

        return new BulkUserLookup(existingEmails, existingPayrolls, existingNationalIds, validRoleIds, departmentIds, managerIds);
    }

    public async Task<IReadOnlyList<BulkUserRowError>> InsertUsersAsync(
        int companyId,
        IReadOnlyList<BulkUserToImport> users,
        CancellationToken cancellationToken)
    {
        if (users.Count == 0) return [];

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            await InsertBatchAsync(connection, transaction, companyId, users, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return [];
        }
        catch (PostgresException exception) when (IsRowConstraintError(exception))
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return await InsertIndividuallyAsync(connection, companyId, users, cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    private static async Task InsertBatchAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int companyId,
        IReadOnlyList<BulkUserToImport> users,
        CancellationToken cancellationToken)
    {
        var parameters = new DynamicParameters();
        parameters.Add("companyId", companyId);
        var values = new List<string>(users.Count);
        var index = 0;
        foreach (var user in users)
        {
            values.Add($"(@companyId, @name{index}, @email{index}, @payroll{index}, @nationalId{index}, " +
                       $"@position{index}, @department{index}, @manager{index}, @employment{index}, " +
                       $"@passwordHash{index}, 1, @role{index})");
            parameters.Add($"name{index}", user.Name);
            parameters.Add($"email{index}", user.Email);
            parameters.Add($"payroll{index}", user.PayrollNumber);
            parameters.Add($"nationalId{index}", user.NationalId);
            parameters.Add($"position{index}", user.Position);
            parameters.Add($"department{index}", user.DepartmentId);
            parameters.Add($"manager{index}", user.ManagerId);
            parameters.Add($"employment{index}", user.EmploymentDate);
            parameters.Add($"passwordHash{index}", user.PasswordHash);
            parameters.Add($"role{index}", user.RoleId);
            index++;
        }

        var insertSql = $"""
            INSERT INTO users (
                company_id, name, email, payroll_number, national_id,
                position, department_id, manager_id, employment_date, password_hash,
                password_change_required, role_id
            )
            VALUES {string.Join(", ", values)}
            RETURNING id
            """;
        var userIds = (await connection.QueryAsync<int>(new CommandDefinition(
            insertSql, parameters, transaction, cancellationToken: cancellationToken))).ToArray();

        var companyValues = new List<string>(userIds.Length);
        var companyParameters = new DynamicParameters();
        for (var userIndex = 0; userIndex < userIds.Length; userIndex++)
        {
            companyValues.Add($"(@userId{userIndex}, @companyId, TRUE)");
            companyParameters.Add($"userId{userIndex}", userIds[userIndex]);
        }
        companyParameters.Add("companyId", companyId);

        await connection.ExecuteAsync(new CommandDefinition(
            $"""
            INSERT INTO user_companies (user_id, company_id, is_primary)
            VALUES {string.Join(", ", companyValues)}
            ON CONFLICT (user_id, company_id) DO NOTHING
            """,
            companyParameters,
            transaction,
            cancellationToken: cancellationToken));
    }

    private static async Task<IReadOnlyList<BulkUserRowError>> InsertIndividuallyAsync(
        NpgsqlConnection connection,
        int companyId,
        IReadOnlyList<BulkUserToImport> users,
        CancellationToken cancellationToken)
    {
        var errors = new List<BulkUserRowError>();
        foreach (var user in users)
        {
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            try
            {
                await InsertBatchAsync(connection, transaction, companyId, [user], cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (PostgresException exception) when (IsRowConstraintError(exception))
            {
                await transaction.RollbackAsync(CancellationToken.None);
                errors.Add(new BulkUserRowError(user.RowNumber, [GetRowConstraintMessage(exception)]));
            }
            catch
            {
                await transaction.RollbackAsync(CancellationToken.None);
                throw;
            }
        }

        return errors;
    }

    private static bool IsRowConstraintError(PostgresException exception) =>
        exception.SqlState is PostgresErrorCodes.UniqueViolation
            or PostgresErrorCodes.ForeignKeyViolation
            or PostgresErrorCodes.NotNullViolation
            or PostgresErrorCodes.CheckViolation;

    private static string GetRowConstraintMessage(PostgresException exception) =>
        exception.SqlState switch
        {
            PostgresErrorCodes.UniqueViolation => "This value already exists. Please use a different value.",
            PostgresErrorCodes.ForeignKeyViolation => "Invalid reference. The referenced record does not exist.",
            PostgresErrorCodes.NotNullViolation => "Required field is missing.",
            PostgresErrorCodes.CheckViolation => "A field value is outside the allowed range.",
            _ => "The row could not be imported."
        };

    private sealed record IdNameRow(int Id, string Name);
}
