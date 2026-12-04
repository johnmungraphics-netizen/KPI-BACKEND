using Dapper;
using Kpi.Application.Companies;
using Kpi.Domain.Companies;
using Npgsql;

namespace Kpi.Infrastructure.Companies;

public sealed class PostgresCompanyOnboardingRepository(NpgsqlDataSource dataSource) : ICompanyOnboardingRepository
{
    static PostgresCompanyOnboardingRepository()
    {
        DefaultTypeMap.MatchNamesWithUnderscores = true;
    }

    public async Task<CompanyOnboardingResult> CreateAsync(
        CompanyOnboardingCommand command,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            var duplicateCompany = await connection.ExecuteScalarAsync<bool>(new CommandDefinition(
                "SELECT EXISTS(SELECT 1 FROM companies WHERE name = @name AND is_deleted = 0)",
                new { command.Name },
                transaction,
                cancellationToken: cancellationToken));
            if (duplicateCompany)
                throw new CompanyOnboardingException("Company with this name already exists");

            var emails = command.HrUsers.Select(user => user.Email)
                .Concat(command.Managers.Select(manager => manager.Email))
                .Concat(command.Employees.Select(employee => employee.Email))
                .Where(email => email is not null)
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            foreach (var email in emails)
            {
                var existingUser = await connection.ExecuteScalarAsync<bool>(new CommandDefinition(
                    "SELECT EXISTS(SELECT 1 FROM users WHERE email = @email AND is_deleted = 0)",
                    new { email },
                    transaction,
                    cancellationToken: cancellationToken));
                if (existingUser)
                    throw new CompanyOnboardingException($"User with email {email} already exists");
            }

            var company = await connection.QuerySingleAsync<CompanyRecord>(new CommandDefinition(
                """
                INSERT INTO companies (name, domain, created_by)
                VALUES (@Name, @Domain, @CreatedBy)
                RETURNING id, name
                """,
                new { command.Name, command.Domain, command.CreatedBy },
                transaction,
                cancellationToken: cancellationToken));

            var roleRows = await connection.QueryAsync<RoleRow>(new CommandDefinition(
                "SELECT id, name FROM roles WHERE name IN ('hr', 'managers', 'employees')",
                transaction: transaction,
                cancellationToken: cancellationToken));
            var roleIds = roleRows.ToDictionary(role => role.Name, role => role.Id, StringComparer.Ordinal);
            RequireRole(roleIds, "hr", "HR role not found in database");
            RequireRole(roleIds, "managers", "Managers role not found in database");
            RequireRole(roleIds, "employees", "Employees role not found in database");

            var departmentMap = new Dictionary<string, DepartmentRecord>(StringComparer.Ordinal);
            foreach (var departmentName in command.Departments)
            {
                var department = await connection.QuerySingleAsync<DepartmentRecord>(new CommandDefinition(
                    """
                    INSERT INTO departments (name, company_id, created_by)
                    VALUES (@Name, @CompanyId, @CreatedBy)
                    RETURNING id, name
                    """,
                    new { Name = departmentName, CompanyId = company.Id, command.CreatedBy },
                    transaction,
                    cancellationToken: cancellationToken));
                departmentMap[departmentName] = department;
            }

            var createdHrUsers = new List<OnboardedUserRecord>();
            foreach (var hrUser in command.HrUsers)
            {
                if (string.IsNullOrEmpty(hrUser.PayrollNumber))
                    throw new CompanyOnboardingException($"Payroll number is required for HR user: {hrUser.Email}");

                var createdUser = await InsertUserAsync(
                    connection, transaction, hrUser.Name, hrUser.Email, hrUser.PasswordHash,
                    hrUser.PayrollNumber, roleIds["hr"], company.Id, null, null, null, null,
                    command.CreatedBy, cancellationToken);

                await InsertUserCompanyAsync(
                    connection, transaction, createdUser.Id, company.Id,
                    createdHrUsers.Count == 0, ignoreConflict: false, cancellationToken);
                createdHrUsers.Add(createdUser);
            }

            var createdManagers = new List<OnboardedUserRecord>();
            foreach (var manager in command.Managers)
            {
                if (string.IsNullOrEmpty(manager.PayrollNumber))
                    throw new CompanyOnboardingException($"Payroll number is required for manager: {manager.Email}");

                var createdUser = await InsertUserAsync(
                    connection, transaction, manager.Name, manager.Email, manager.PasswordHash,
                    manager.PayrollNumber, roleIds["managers"], company.Id, null, null, null, null,
                    command.CreatedBy, cancellationToken);

                await InsertUserCompanyAsync(
                    connection, transaction, createdUser.Id, company.Id, true,
                    ignoreConflict: false, cancellationToken);

                foreach (var departmentName in manager.Departments)
                {
                    if (!departmentMap.TryGetValue(departmentName, out var department)) continue;

                    await connection.ExecuteAsync(new CommandDefinition(
                        """
                        INSERT INTO manager_departments
                            (manager_id, department_id, company_id, managerial_level, created_by, updated_by)
                        VALUES
                            (@ManagerId, @DepartmentId, @CompanyId, @ManagerialLevel, @CreatedBy, @CreatedBy)
                        ON CONFLICT (manager_id, department_id) DO UPDATE
                        SET managerial_level = EXCLUDED.managerial_level,
                            is_deleted = 0,
                            is_active = 1,
                            updated_at = CURRENT_TIMESTAMP,
                            updated_by = EXCLUDED.updated_by
                        """,
                        new
                        {
                            ManagerId = createdUser.Id,
                            DepartmentId = department.Id,
                            CompanyId = company.Id,
                            manager.ManagerialLevel,
                            CreatedBy = command.CreatedBy
                        },
                        transaction,
                        cancellationToken: cancellationToken));
                }

                createdManagers.Add(createdUser);
            }

            var createdEmployees = new List<OnboardedUserRecord>();
            foreach (var employee in command.Employees)
            {
                int? departmentId = null;
                if (employee.Department is not null &&
                    departmentMap.TryGetValue(employee.Department, out var department))
                {
                    departmentId = department.Id;
                }

                var createdUser = await InsertUserAsync(
                    connection, transaction, employee.Name, employee.Email, employee.PasswordHash,
                    employee.PayrollNumber, roleIds["employees"], company.Id, departmentId,
                    employee.NationalId, employee.Position, employee.EmploymentDate,
                    command.CreatedBy, cancellationToken);

                await InsertUserCompanyAsync(
                    connection, transaction, createdUser.Id, company.Id, true,
                    ignoreConflict: true, cancellationToken);
                createdEmployees.Add(createdUser);
            }

            await transaction.CommitAsync(cancellationToken);
            return new CompanyOnboardingResult(
                company.Id,
                company,
                departmentMap.Values.ToArray(),
                createdHrUsers,
                createdManagers,
                createdEmployees);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            if (exception.ConstraintName == "idx_companies_name_unique")
                throw new CompanyOnboardingException("Company with this name already exists", exception, 400);
            throw new CompanyOnboardingException(
                "This value already exists. Please use a different value.", exception, 400);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw new CompanyOnboardingException(
                "Invalid reference. The referenced record does not exist.", exception, 400);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.NotNullViolation)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw new CompanyOnboardingException(
                "Required field is missing.", exception, 400);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    private static async Task<OnboardedUserRecord> InsertUserAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string? name,
        string? email,
        string passwordHash,
        string? payrollNumber,
        int roleId,
        int companyId,
        int? departmentId,
        string? nationalId,
        string? position,
        DateOnly? employmentDate,
        int createdBy,
        CancellationToken cancellationToken)
    {
        return await connection.QuerySingleAsync<OnboardedUserRecord>(new CommandDefinition(
            """
            INSERT INTO users
                (name, email, password_hash, payroll_number, role_id, company_id, department_id,
                 national_id, position, employment_date, is_active, created_by)
            VALUES
                (@Name, @Email, @PasswordHash, @PayrollNumber, @RoleId, @CompanyId, @DepartmentId,
                 @NationalId, @Position, @EmploymentDate, 1, @CreatedBy)
            RETURNING id, name, email
            """,
            new
            {
                Name = name,
                Email = email,
                PasswordHash = passwordHash,
                PayrollNumber = payrollNumber,
                RoleId = roleId,
                CompanyId = companyId,
                DepartmentId = departmentId,
                NationalId = nationalId,
                Position = position,
                EmploymentDate = employmentDate,
                CreatedBy = createdBy
            },
            transaction,
            cancellationToken: cancellationToken));
    }

    private static Task<int> InsertUserCompanyAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int userId,
        int companyId,
        bool isPrimary,
        bool ignoreConflict,
        CancellationToken cancellationToken)
    {
        var conflictClause = ignoreConflict ? "ON CONFLICT (user_id, company_id) DO NOTHING" : string.Empty;
        return connection.ExecuteAsync(new CommandDefinition(
            $"""
            INSERT INTO user_companies (user_id, company_id, is_primary)
            VALUES (@userId, @companyId, @isPrimary)
            {conflictClause}
            """,
            new { userId, companyId, isPrimary },
            transaction,
            cancellationToken: cancellationToken));
    }

    private static void RequireRole(IReadOnlyDictionary<string, int> roleIds, string roleName, string errorMessage)
    {
        if (!roleIds.ContainsKey(roleName))
            throw new CompanyOnboardingException(errorMessage);
    }

    private sealed record RoleRow(int Id, string Name);
}
