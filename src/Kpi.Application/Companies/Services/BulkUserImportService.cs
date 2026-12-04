using Kpi.Application.Auth;

namespace Kpi.Application.Companies;

public sealed class BulkUserImportService(
    IEmployeeSpreadsheetReader spreadsheetReader,
    IBulkUserImportRepository repository,
    IPasswordHasher passwordHasher,
    string? defaultEmployeePassword)
{
    private const int BatchSize = 100;

    public async Task<BulkUserImportResult> ImportAsync(
        int companyId,
        byte[] fileContent,
        CancellationToken cancellationToken)
    {
        if (fileContent.Length == 0) throw new CompanyOnboardingException("Excel file is required");

        var rows = spreadsheetReader.ReadFirstSheet(fileContent);
        if (rows.Count == 0) throw new CompanyOnboardingException("Excel file is empty");

        var emails = rows.Select(row => ReadValue(row.Values, "Email", "email")?.Trim())
            .Where(value => !string.IsNullOrEmpty(value)).Cast<string>().Distinct(StringComparer.Ordinal).ToArray();
        var payrollNumbers = rows.Select(row => ReadValue(row.Values, "Payroll Number", "payroll_number"))
            .Where(value => !string.IsNullOrEmpty(value)).Cast<string>().Distinct(StringComparer.Ordinal).ToArray();
        var nationalIds = rows.Select(row => ReadValue(row.Values, "National ID", "national_id"))
            .Where(value => !string.IsNullOrEmpty(value)).Cast<string>().Distinct(StringComparer.Ordinal).ToArray();
        var departmentNames = rows.Select(row => ReadValue(row.Values, "Department", "department"))
            .Where(value => !string.IsNullOrEmpty(value)).Cast<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var managerEmails = rows.Select(row => ReadValue(row.Values, "Manager Email", "manager_email"))
            .Where(value => !string.IsNullOrEmpty(value)).Cast<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        var lookup = await repository.GetLookupAsync(
            companyId, emails, payrollNumbers, nationalIds, departmentNames, managerEmails, cancellationToken);
        var existingEmails = new HashSet<string>(lookup.ExistingEmails, StringComparer.Ordinal);
        var existingPayrolls = new HashSet<string>(lookup.ExistingPayrollNumbers, StringComparer.Ordinal);
        var existingNationalIds = new HashSet<string>(lookup.ExistingNationalIds, StringComparer.Ordinal);
        var errors = new List<BulkUserRowError>();
        var validUsers = new List<BulkUserToImport>();
        var skipped = 0;
        var employeePassword = string.IsNullOrEmpty(defaultEmployeePassword)
            ? "Africa.1"
            : defaultEmployeePassword;

        foreach (var row in rows)
        {
            var name = ReadValue(row.Values, "Name", "name");
            var email = ReadValue(row.Values, "Email", "email")?.Trim() ?? string.Empty;
            var payrollNumber = ReadValue(row.Values, "Payroll Number", "payroll_number") ?? string.Empty;
            var nationalId = ReadValue(row.Values, "National ID", "national_id");
            var position = ReadValue(row.Values, "Position", "position");
            var departmentName = ReadValue(row.Values, "Department", "department");
            var managerEmail = ReadValue(row.Values, "Manager Email", "manager_email");
            var employmentDateValue = ReadValue(row.Values, "Employment Date", "employment_date");
            var roleIdValue = ReadValue(row.Values, "Role ID", "role_id");
            var password = ReadValue(row.Values, "Password", "password");
            if (string.IsNullOrEmpty(password)) password = employeePassword;

            var rowErrors = new List<string>();
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrEmpty(email) || string.IsNullOrEmpty(payrollNumber))
            {
                rowErrors.Add("Missing required fields (Name, Email, or Payroll Number)");
            }

            if (!string.IsNullOrEmpty(email) && existingEmails.Contains(email))
            {
                rowErrors.Add($"Email {email} already exists");
            }

            if (!string.IsNullOrEmpty(payrollNumber) && existingPayrolls.Contains(payrollNumber))
            {
                rowErrors.Add($"Payroll number {payrollNumber} already exists");
            }

            if (!string.IsNullOrEmpty(nationalId) && existingNationalIds.Contains(nationalId))
            {
                rowErrors.Add($"National ID {nationalId} already exists");
            }

            var roleId = 4;
            if (!string.IsNullOrEmpty(roleIdValue) &&
                !int.TryParse(roleIdValue, System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out roleId))
            {
                rowErrors.Add("Invalid Role ID");
            }
            else if (!lookup.ValidRoleIds.Contains(roleId))
            {
                rowErrors.Add($"Role ID {roleId} does not exist");
            }

            DateOnly? employmentDate = null;
            try
            {
                employmentDate = ParseEmploymentDate(employmentDateValue);
            }
            catch (FormatException)
            {
                rowErrors.Add("Invalid Employment Date");
            }

            if (rowErrors.Count > 0)
            {
                errors.Add(new BulkUserRowError(row.RowNumber, rowErrors));
                skipped++;
                continue;
            }

            var normalizedDepartment = departmentName?.ToLowerInvariant();
            var normalizedManagerEmail = managerEmail?.ToLowerInvariant();
            lookup.DepartmentIds.TryGetValue(normalizedDepartment ?? string.Empty, out var departmentId);
            lookup.ManagerIds.TryGetValue(normalizedManagerEmail ?? string.Empty, out var managerId);

            validUsers.Add(new BulkUserToImport(
                row.RowNumber,
                name?.Trim() ?? string.Empty,
                email,
                payrollNumber,
                string.IsNullOrEmpty(nationalId) ? null : nationalId,
                string.IsNullOrEmpty(position) ? null : position,
                departmentId == 0 ? null : departmentId,
                managerId == 0 ? null : managerId,
                employmentDate,
                passwordHasher.Hash(password, 12),
                roleId));

            existingEmails.Add(email);
            existingPayrolls.Add(payrollNumber);
            if (!string.IsNullOrEmpty(nationalId)) existingNationalIds.Add(nationalId);
        }

        var imported = 0;
        for (var index = 0; index < validUsers.Count; index += BatchSize)
        {
            var batch = validUsers.Skip(index).Take(BatchSize).ToArray();
            var insertErrors = await repository.InsertUsersAsync(companyId, batch, cancellationToken);
            errors.AddRange(insertErrors);
            imported += batch.Length - insertErrors.Count;
            skipped += insertErrors.Count;
        }

        return new BulkUserImportResult(
            imported,
            skipped,
            rows.Count,
            errors);
    }

    private static string? ReadValue(IReadOnlyDictionary<string, string?> values, string primaryKey, string alternateKey)
    {
        if (values.TryGetValue(primaryKey, out var primary) && !string.IsNullOrEmpty(primary)) return primary;
        return values.TryGetValue(alternateKey, out var alternate) ? alternate : null;
    }

    private static DateOnly? ParseEmploymentDate(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        if (DateOnly.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var date)) return date;
        if (DateTime.TryParse(value, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var dateTime))
            return DateOnly.FromDateTime(dateTime);
        throw new FormatException("Invalid employment date");
    }
}
