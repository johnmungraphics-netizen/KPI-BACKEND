using Kpi.Application.Auth;

namespace Kpi.Application.Companies;

public sealed class CompanyOnboardingService(
    ICompanyOnboardingRepository repository,
    IPasswordHasher passwordHasher,
    string? defaultEmployeePassword)
{
    public async Task<CompanyOnboardingResult> CreateAsync(
        CompanyOnboardingRequest request,
        int createdBy,
        CancellationToken cancellationToken)
    {
        var companyName = !string.IsNullOrEmpty(request.CompanyName) ? request.CompanyName : request.Name;
        if (string.IsNullOrEmpty(companyName))
            throw new CompanyOnboardingException("Company name is required");

        var hrUsers = request.HrUsers?.ToList() ?? [];
        var managers = request.Managers ?? [];
        var employees = request.Employees ?? [];

        HashedOnboardingUser? legacyHr = null;
        if (!string.IsNullOrEmpty(request.HrEmail))
        {
            legacyHr = new HashedOnboardingUser(
                string.IsNullOrEmpty(request.HrName) ? "HR User" : request.HrName,
                request.HrEmail,
                passwordHasher.Hash(request.HrPassword ?? throw new InvalidOperationException("Password is required for legacy HR user.")),
                request.HrPayrollNumber);
        }

        if (hrUsers.Count == 0 && legacyHr is null)
            throw new CompanyOnboardingException("At least one HR user is required");

        var hashedHrUsers = new List<HashedOnboardingUser>();
        if (legacyHr is not null) hashedHrUsers.Add(legacyHr);
        foreach (var user in hrUsers)
        {
            hashedHrUsers.Add(new HashedOnboardingUser(
                user.Name,
                user.Email,
                passwordHasher.Hash(user.Password ?? throw new InvalidOperationException("Password is required for HR user.")),
                user.PayrollNumber));
        }

        var hashedManagers = new List<HashedOnboardingManager>(managers.Count);
        foreach (var manager in managers)
        {
            hashedManagers.Add(new HashedOnboardingManager(
                manager.Name,
                manager.Email,
                passwordHasher.Hash(manager.Password ?? throw new InvalidOperationException("Password is required for manager.")),
                manager.PayrollNumber,
                manager.Departments ?? [],
                NormalizeManagerialLevel(manager.ManagerialLevel)));
        }

        var employeePassword = string.IsNullOrEmpty(defaultEmployeePassword)
            ? "Africa.1"
            : defaultEmployeePassword;
        var hashedEmployees = new List<HashedOnboardingEmployee>(employees.Count);
        foreach (var employee in employees)
        {
            DateOnly? employmentDate = null;
            if (!string.IsNullOrWhiteSpace(employee.EmploymentDate))
            {
                if (DateOnly.TryParse(employee.EmploymentDate, System.Globalization.CultureInfo.InvariantCulture, out var parsedDate))
                {
                    employmentDate = parsedDate;
                }
                else if (DateTime.TryParse(employee.EmploymentDate, System.Globalization.CultureInfo.InvariantCulture,
                             System.Globalization.DateTimeStyles.AssumeUniversal, out var parsedDateTime))
                {
                    employmentDate = DateOnly.FromDateTime(parsedDateTime);
                }
                else
                {
                    throw new CompanyOnboardingException($"Invalid employment date for employee: {employee.Email}");
                }
            }

            hashedEmployees.Add(new HashedOnboardingEmployee(
                employee.Name,
                employee.Email,
                passwordHasher.Hash(employeePassword),
                employee.PayrollNumber,
                employee.NationalId,
                employee.Department,
                employee.Position,
                employmentDate));
        }

        var command = new CompanyOnboardingCommand(
            companyName,
            string.IsNullOrEmpty(request.CompanyDomain) ? request.Domain : request.CompanyDomain,
            createdBy,
            request.Departments ?? [],
            hashedHrUsers,
            hashedManagers,
            hashedEmployees);
        return await repository.CreateAsync(command, cancellationToken);
    }

    private static int NormalizeManagerialLevel(object? value)
    {
        if (value is bool) return 1;
        if (value is null) return 1;
        if (!double.TryParse(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture),
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var numericLevel))
            return 1;
        return numericLevel is >= 1 and <= 6 && numericLevel == Math.Truncate(numericLevel)
            ? (int)numericLevel
            : 1;
    }
}
