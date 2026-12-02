using Dapper;
using Kpi.Application.Auth;
using Kpi.Domain.Auth;
using Npgsql;

namespace Kpi.Infrastructure.Auth;

public sealed class PostgresAuthenticationRepository(NpgsqlDataSource dataSource) : IAuthenticationRepository
{
    static PostgresAuthenticationRepository()
    {
        DefaultTypeMap.MatchNamesWithUnderscores = true;
    }

    public async Task<UserAccount?> FindUserForLoginAsync(string email, string payrollNumber, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT u.id, u.name, u.email, u.payroll_number, u.national_id, u.position,
                   u.employment_date, u.manager_id, u.department_id, u.company_id, u.signature,
                   u.password_hash, u.password_change_required <> 0 AS password_change_required,
                   u.role_id, r.name AS role, mp.permission_level, u.is_active <> 0 AS is_active,
                   (SELECT md.managerial_level
                    FROM manager_departments md
                    WHERE md.manager_id = u.id AND md.department_id = u.department_id
                      AND md.is_active = 1 AND md.is_deleted = 0
                    LIMIT 1) AS managerial_level,
                   (SELECT json_agg(json_build_object(
                       'department_id', md.department_id,
                       'managerial_level', md.managerial_level
                   ) ORDER BY md.department_id)::text
                    FROM manager_departments md
                    WHERE md.manager_id = u.id AND md.is_active = 1 AND md.is_deleted = 0)
                    AS managerial_departments_json
            FROM users u
            JOIN roles r ON r.id = u.role_id
            LEFT JOIN module_permissions mp ON mp.user_id = u.id
              AND mp.module_name = 'bonus_management' AND mp.is_deleted = 0
            WHERE ((@email <> '' AND LOWER(TRIM(u.email)) = @email)
                OR (@payrollNumber <> '' AND TRIM(u.payroll_number) = @payrollNumber))
              AND u.is_deleted = 0
            LIMIT 1
            """;

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<UserAccount>(
            new CommandDefinition(sql, new { email, payrollNumber }, cancellationToken: cancellationToken));
    }

    public async Task<IReadOnlyList<CompanyAccount>> GetLoginCompaniesAsync(int userId, int roleId, int fallbackCompanyId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        if (roleId == 1)
        {
            const string adminSql = """
                SELECT id, name, domain, logo_url, TRUE AS is_primary
                FROM companies WHERE id = 1
                """;
            return (await connection.QueryAsync<CompanyAccount>(
                new CommandDefinition(adminSql, cancellationToken: cancellationToken))).AsList();
        }

        const string sql = """
            SELECT c.id, c.name, c.domain, c.logo_url, uc.is_primary
            FROM companies c
            JOIN user_companies uc ON uc.company_id = c.id
            WHERE uc.user_id = @userId AND uc.is_active = 1 AND uc.is_deleted = 0
              AND c.is_active = 1 AND c.is_deleted = 0
            ORDER BY uc.is_primary DESC, c.name
            """;
        var companies = (await connection.QueryAsync<CompanyAccount>(
            new CommandDefinition(sql, new { userId }, cancellationToken: cancellationToken))).AsList();
        if (companies.Count != 0 || fallbackCompanyId <= 0) return companies;

        const string fallbackSql = """
            SELECT id, name, domain, logo_url, TRUE AS is_primary
            FROM companies WHERE id = @fallbackCompanyId AND is_active = 1 AND is_deleted = 0
            """;
        return (await connection.QueryAsync<CompanyAccount>(
            new CommandDefinition(fallbackSql, new { fallbackCompanyId }, cancellationToken: cancellationToken))).AsList();
    }

    public async Task<AuthenticatedAccount?> GetAuthenticatedAccountAsync(int userId, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT u.id, u.name, u.email, u.payroll_number, u.department_id, u.position,
                   u.company_id, r.id AS role_id, r.name AS role,
                   u.is_active <> 0 AS is_active, u.is_deleted <> 0 AS is_deleted
            FROM users u
            JOIN roles r ON r.id = u.role_id
            WHERE u.id = @userId
            """;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<AuthenticatedAccount>(
            new CommandDefinition(sql, new { userId }, cancellationToken: cancellationToken));
    }

    public async Task<bool> HasCompanyAccessAsync(int userId, int companyId, CancellationToken cancellationToken)
    {
        const string sql = "SELECT EXISTS(SELECT 1 FROM user_companies WHERE user_id = @userId AND company_id = @companyId)";
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await connection.ExecuteScalarAsync<bool>(
            new CommandDefinition(sql, new { userId, companyId }, cancellationToken: cancellationToken));
    }

    public async Task<bool> IsRefreshTokenActiveAsync(string tokenHash, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT EXISTS(
                SELECT 1 FROM refresh_tokens
                WHERE token_hash = @tokenHash AND is_active = 1 AND is_deleted = 0
                  AND revoked_at IS NULL AND expires_at > CURRENT_TIMESTAMP
            )
            """;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await connection.ExecuteScalarAsync<bool>(
            new CommandDefinition(sql, new { tokenHash }, cancellationToken: cancellationToken));
    }

    public async Task StoreRefreshTokenAsync(int userId, string tokenHash, DateTime expiresAt, string? userAgent, string? ipAddress, CancellationToken cancellationToken)
    {
        const string sql = """
            INSERT INTO refresh_tokens (user_id, token_hash, expires_at, user_agent, ip_address, created_by)
            VALUES (@userId, @tokenHash, @expiresAt, @userAgent, @ipAddress, @userId)
            """;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            sql, new { userId, tokenHash, expiresAt, userAgent, ipAddress }, cancellationToken: cancellationToken));
    }

    public async Task RevokeRefreshTokenAsync(string tokenHash, CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE refresh_tokens
            SET revoked_at = CURRENT_TIMESTAMP, updated_at = CURRENT_TIMESTAMP
            WHERE token_hash = @tokenHash
            """;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(sql, new { tokenHash }, cancellationToken: cancellationToken));
    }

    public async Task<UserProfile?> GetUserProfileAsync(int userId, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT u.id, u.name, u.email, r.name AS role, r.id AS role_id, u.payroll_number,
                   u.national_id, u.phone_number, u.department_id, u.position, u.employment_date,
                   u.manager_id, u.company_id, u.signature,
                   u.password_change_required <> 0 AS password_change_required,
                   CASE WHEN md.managerial_level = 1 THEN 1 ELSE 0 END AS is_primary,
                   md.managerial_level, emp_md.managerial_level AS employee_managerial_level,
                   (SELECT json_agg(json_build_object(
                       'department_id', manager_md.department_id,
                       'managerial_level', manager_md.managerial_level
                   ) ORDER BY manager_md.department_id)::text
                    FROM manager_departments manager_md
                    WHERE manager_md.manager_id = u.id
                      AND manager_md.is_deleted = 0 AND manager_md.is_active = 1)
                    AS managerial_departments_json,
                   (SELECT pm.name
                    FROM manager_departments pmd
                    JOIN users pm ON pm.id = pmd.manager_id
                    WHERE pmd.department_id = u.department_id
                      AND pmd.managerial_level = 1 AND pmd.is_deleted = 0
                    LIMIT 1) AS assigned_manager_name
            FROM users u
            JOIN roles r ON r.id = u.role_id
            LEFT JOIN manager_departments md ON md.department_id = u.department_id
              AND md.manager_id = u.id AND md.is_deleted = 0 AND md.is_active = 1
            LEFT JOIN manager_departments emp_md ON emp_md.manager_id = u.id
              AND emp_md.department_id = u.department_id AND emp_md.is_deleted = 0 AND emp_md.is_active = 1
            WHERE u.id = @userId
            """;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<UserProfile>(
            new CommandDefinition(sql, new { userId }, cancellationToken: cancellationToken));
    }

    public async Task<IReadOnlyList<CompanyAccount>> GetUserCompaniesAsync(int userId, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT c.id, c.name, c.domain, c.logo_url, uc.is_primary
            FROM companies c
            JOIN user_companies uc ON uc.company_id = c.id
            WHERE uc.user_id = @userId AND uc.is_active = 1 AND uc.is_deleted = 0
              AND c.is_active = 1 AND c.is_deleted = 0
            ORDER BY uc.is_primary DESC, c.name
            """;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<CompanyAccount>(
            new CommandDefinition(sql, new { userId }, cancellationToken: cancellationToken))).AsList();
    }

    public async Task UpdateProfileAsync(int userId, IReadOnlyDictionary<string, object?> fields, CancellationToken cancellationToken)
    {
        var allowedFields = new HashSet<string>(StringComparer.Ordinal)
        {
            "signature", "name", "email", "department_id", "position",
            "national_id", "phone_number", "payroll_number"
        };
        if (fields.Keys.Any(key => !allowedFields.Contains(key)))
            throw new InvalidOperationException("Unsupported profile field.");

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        foreach (var uniqueField in new[] { "email", "national_id", "payroll_number" })
        {
            if (!fields.TryGetValue(uniqueField, out var value) || value is null) continue;
            var exists = await connection.ExecuteScalarAsync<bool>(new CommandDefinition(
                $"SELECT EXISTS(SELECT 1 FROM users WHERE {uniqueField} = @value AND id <> @userId)",
                new { value, userId }, cancellationToken: cancellationToken));
            if (exists)
            {
                var label = uniqueField switch
                {
                    "national_id" => "National ID",
                    "payroll_number" => "Payroll number",
                    _ => "Email"
                };
                throw new AuthException($"{label} is already taken", 400);
            }
        }

        var assignments = fields.Keys.Select((field, index) => $"{field} = @value{index}").ToArray();
        var parameters = new DynamicParameters();
        parameters.Add("userId", userId);
        var index = 0;
        foreach (var field in fields)
        {
            parameters.Add($"value{index}", field.Value);
            index++;
        }

        var sql = $"UPDATE users SET {string.Join(", ", assignments)}, updated_at = CURRENT_TIMESTAMP WHERE id = @userId";
        await connection.ExecuteAsync(new CommandDefinition(sql, parameters, cancellationToken: cancellationToken));
    }

    public async Task<IReadOnlyDictionary<string, object?>?> GetUpdatedProfileAsync(int userId, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT u.id, u.name, u.email, r.name AS role, r.id AS role_id, u.payroll_number,
                   u.national_id, u.phone_number, u.department_id, u.position, u.employment_date,
                   u.manager_id, u.company_id, u.signature, mp.permission_level
            FROM users u
            JOIN roles r ON r.id = u.role_id
            LEFT JOIN module_permissions mp ON mp.user_id = u.id
              AND mp.module_name = 'bonus_management' AND mp.is_deleted = 0
            WHERE u.id = @userId
            """;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var row = await connection.QuerySingleOrDefaultAsync(
            new CommandDefinition(sql, new { userId }, cancellationToken: cancellationToken));
        return row is IDictionary<string, object?> values
            ? new Dictionary<string, object?>(values)
            : null;
    }

    public async Task<PasswordCredential?> GetPasswordCredentialAsync(int userId, CancellationToken cancellationToken)
    {
        const string sql = "SELECT password_hash FROM users WHERE id = @userId";
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var hash = await connection.QuerySingleOrDefaultAsync<string?>(
            new CommandDefinition(sql, new { userId }, cancellationToken: cancellationToken));
        if (hash is null)
        {
            var exists = await connection.ExecuteScalarAsync<bool>(new CommandDefinition(
                "SELECT EXISTS(SELECT 1 FROM users WHERE id = @userId)",
                new { userId }, cancellationToken: cancellationToken));
            return exists ? new PasswordCredential(true, null) : null;
        }
        return new PasswordCredential(true, hash);
    }

    public async Task UpdatePasswordAsync(int userId, string passwordHash, CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE users
            SET password_hash = @passwordHash, password_change_required = 0, updated_at = CURRENT_TIMESTAMP
            WHERE id = @userId
            """;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            sql, new { userId, passwordHash }, cancellationToken: cancellationToken));
    }
}
