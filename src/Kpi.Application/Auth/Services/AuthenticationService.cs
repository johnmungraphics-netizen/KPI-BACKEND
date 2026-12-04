using Kpi.Domain.Auth;

namespace Kpi.Application.Auth;

public sealed class AuthenticationService(
    IAuthenticationRepository repository,
    IPasswordHasher passwordHasher,
    ITokenService tokenService)
{
    private const int SuperAdminRoleId = 1;
    private const int ManagerRoleId = 2;
    private const int HrRoleId = 3;
    private const int EmployeeRoleId = 4;
    private const int CeoRoleId = 5;
    private const int AssistantManagerRoleId = 6;

    public async Task<(LoginOutcome Login, IssuedTokens Tokens)> LoginAsync(
        string? email,
        string? payrollNumber,
        string? password,
        string? userAgent,
        string? ipAddress,
        CancellationToken cancellationToken)
    {
        var normalizedEmail = email?.Trim().ToLowerInvariant();
        var normalizedPayrollNumber = payrollNumber?.Trim();
        var identifier = normalizedEmail ?? normalizedPayrollNumber;
        if (string.IsNullOrWhiteSpace(identifier) || string.IsNullOrEmpty(password))
        {
            throw new AuthException("Email/Payroll number and password are required", 401);
        }

        var user = await repository.FindUserForLoginAsync(
            normalizedEmail ?? string.Empty,
            normalizedEmail is null ? normalizedPayrollNumber ?? string.Empty : string.Empty,
            cancellationToken);

        if (user is null)
        {
            throw new AuthException("Invalid credentials", 401);
        }

        if (!user.IsActive)
        {
            throw new AuthException("Your account has been deactivated. Please contact your manager for assistance.", 401);
        }

        if (!passwordHasher.Verify(password, user.PasswordHash ?? string.Empty))
        {
            throw new AuthException("Invalid credentials", 401);
        }

        var companies = await repository.GetLoginCompaniesAsync(
            user.Id, user.RoleId, user.CompanyId, cancellationToken);
        if (companies.Count == 0)
        {
            if (user.RoleId == SuperAdminRoleId)
                throw new AuthException("Company ID 1 not found. Please ensure the default company exists.", 401);
            throw new AuthException("User must be associated with at least one company", 401);
        }

        var selectedCompanyId = companies.FirstOrDefault(company => company.IsPrimary)?.Id ?? companies[0].Id;
        var login = new LoginOutcome(user, companies, selectedCompanyId);
        var tokens = await IssueTokensAsync(user.Id, user.RoleId, selectedCompanyId, userAgent, ipAddress, cancellationToken);
        return (login, tokens);
    }

    public async Task<IssuedTokens> RefreshAsync(string? refreshToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken) ||
            !tokenService.TryReadRefreshToken(refreshToken, out var claims) ||
            !await repository.IsRefreshTokenActiveAsync(tokenService.HashToken(refreshToken), cancellationToken))
        {
            throw new AuthException("Invalid refresh token", 401);
        }

        return new IssuedTokens(
            tokenService.CreateAccessToken(claims.UserId, claims.RoleId, claims.CompanyId),
            refreshToken,
            string.Empty,
            DateTimeOffset.UtcNow.AddMinutes(15).ToUnixTimeMilliseconds());
    }

    public async Task LogoutAsync(string? refreshToken, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(refreshToken))
        {
            await repository.RevokeRefreshTokenAsync(tokenService.HashToken(refreshToken), cancellationToken);
        }
    }

    public async Task<(int CompanyId, IssuedTokens Tokens)> SelectCompanyAsync(int userId, int roleId, int? companyId, string? userAgent, string? ipAddress, CancellationToken cancellationToken)
    {
        if (companyId is null or <= 0)
        {
            throw new AuthException("Company ID is required", 400);
        }

        if (!await repository.HasCompanyAccessAsync(userId, companyId.Value, cancellationToken))
        {
            throw new AuthException("You do not have access to this company", 400);
        }

        var tokens = await IssueTokensAsync(userId, roleId, companyId, userAgent, ipAddress, cancellationToken);
        return (companyId.Value, tokens);
    }

    public async Task<AuthenticatedAccount> ValidateSessionAsync(int userId, int? companyId, CancellationToken cancellationToken)
    {
        var user = await repository.GetAuthenticatedAccountAsync(userId, cancellationToken);
        if (user is null || !user.IsActive || user.IsDeleted)
        {
            throw new AuthException("Access denied. User account not found, inactive, or deleted. Please contact your administrator.", 403);
        }

        var effectiveCompanyId = user.RoleId == SuperAdminRoleId ? companyId ?? 1 : companyId ?? user.CompanyId;
        if (user.RoleId != SuperAdminRoleId && effectiveCompanyId <= 0)
        {
            throw new AuthException("Company must be selected", 403);
        }

        if (user.RoleId != SuperAdminRoleId && effectiveCompanyId != user.CompanyId &&
            !await repository.HasCompanyAccessAsync(userId, effectiveCompanyId, cancellationToken))
        {
            throw new AuthException("User does not have access to this company", 403);
        }

        return user with { CompanyId = effectiveCompanyId };
    }

    public async Task<CurrentUserOutcome> GetCurrentUserAsync(int userId, CancellationToken cancellationToken)
    {
        var user = await repository.GetUserProfileAsync(userId, cancellationToken)
            ?? throw new AuthException("User not found", 400);
        var companies = await repository.GetUserCompaniesAsync(userId, cancellationToken);
        return new CurrentUserOutcome(user, companies);
    }

    public async Task<ProfileUpdateOutcome> UpdateProfileAsync(int userId, int roleId, ProfileUpdate update, CancellationToken cancellationToken)
    {
        var employeeLike = roleId is EmployeeRoleId or AssistantManagerRoleId;
        var restricted = roleId == HrRoleId || employeeLike;
        if (restricted && (update.Name is not null || update.Email is not null ||
                           update.DepartmentId is not null || update.Position is not null ||
                           update.PayrollNumber is not null))
        {
            var message = employeeLike
                ? "Employees and Assistant Managers can only update their signature, phone number, and national ID. Contact HR to update other profile information."
                : "HR users can only update their signature, phone number, and national ID through the profile page. Other fields can be updated through the Users management section.";
            throw new AuthException(message, 400);
        }

        var fields = new Dictionary<string, object?>();
        if (update.SignatureWasSet) fields["signature"] = update.Signature;
        if (!string.IsNullOrWhiteSpace(update.Name)) fields["name"] = update.Name.Trim();
        if (!string.IsNullOrWhiteSpace(update.Email)) fields["email"] = update.Email.Trim();
        if (update.DepartmentIdWasSet) fields["department_id"] = update.DepartmentId;
        if (update.PositionWasSet) fields["position"] = NullIfBlank(update.Position);
        if (update.NationalIdWasSet) fields["national_id"] = NullIfBlank(update.NationalId);
        if (update.PhoneNumberWasSet)
        {
            fields["phone_number"] = string.IsNullOrWhiteSpace(update.PhoneNumber)
                ? null
                : NormalizeKenyanPhone(update.PhoneNumber);
            if (!string.IsNullOrWhiteSpace(update.PhoneNumber) && fields["phone_number"] is null)
            {
                throw new AuthException("Invalid phone number. Use format 07XXXXXXXX or 254XXXXXXXXX", 400);
            }
        }
        if (!string.IsNullOrWhiteSpace(update.PayrollNumber)) fields["payroll_number"] = update.PayrollNumber.Trim();
        if (fields.Count == 0) throw new AuthException("No fields to update", 400);

        await repository.UpdateProfileAsync(userId, fields, cancellationToken);
        var updatedUser = await repository.GetUpdatedProfileAsync(userId, cancellationToken)
            ?? throw new AuthException("User not found", 400);
        return new ProfileUpdateOutcome(updatedUser);
    }

    public async Task ChangePasswordAsync(int userId, string? oldPassword, string? newPassword, string? confirmPassword, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(newPassword) || string.IsNullOrEmpty(confirmPassword))
            throw new AuthException("New password and confirm password are required", 400);
        if (newPassword != confirmPassword)
            throw new AuthException("New password and confirm password do not match", 400);
        if (newPassword.Length < 6)
            throw new AuthException("New password must be at least 6 characters long", 400);

        var credential = await repository.GetPasswordCredentialAsync(userId, cancellationToken)
            ?? throw new AuthException("User not found", 400);
        if (!credential.UserExists)
            throw new AuthException("User not found", 400);

        if (!string.IsNullOrEmpty(oldPassword))
        {
            if (string.IsNullOrEmpty(credential.PasswordHash))
                throw new AuthException("No password set for this account. Please contact administrator.", 400);
            if (!passwordHasher.Verify(oldPassword, credential.PasswordHash))
                throw new AuthException("Old password is incorrect", 400);
            if (oldPassword == newPassword)
                throw new AuthException("New password must be different from old password", 400);
        }

        await repository.UpdatePasswordAsync(userId, passwordHasher.Hash(newPassword), cancellationToken);
    }

    private async Task<IssuedTokens> IssueTokensAsync(int userId, int roleId, int? companyId, string? userAgent, string? ipAddress, CancellationToken cancellationToken)
    {
        var refreshToken = tokenService.CreateRefreshToken(userId, roleId, companyId);
        await repository.StoreRefreshTokenAsync(
            userId,
            tokenService.HashToken(refreshToken),
            tokenService.GetRefreshTokenExpiry(),
            userAgent,
            ipAddress,
            cancellationToken);

        return new IssuedTokens(
            tokenService.CreateAccessToken(userId, roleId, companyId),
            refreshToken,
            tokenService.CreateCsrfToken(userId),
            DateTimeOffset.UtcNow.AddMinutes(15).ToUnixTimeMilliseconds());
    }

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? NormalizeKenyanPhone(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return null;
        var value = new string(phone.Trim().Where(character => !char.IsWhiteSpace(character) && character is not '-' and not '(' and not ')').ToArray());
        if (value.StartsWith("+254", StringComparison.Ordinal)) value = "254" + value[4..];
        else if (value.StartsWith('0') && value.Length == 10) value = "254" + value[1..];
        else if (value.Length == 9 && (value[0] == '1' || value[0] == '7')) value = "254" + value;
        return System.Text.RegularExpressions.Regex.IsMatch(value, "^254\\d{9}$") ? value : null;
    }
}
