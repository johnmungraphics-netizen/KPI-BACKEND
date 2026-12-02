using System.Text.Json;
using System.Text.Json.Serialization;
using Kpi.Application.Auth;
using Kpi.Domain.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kpi.Api.Controllers;

[ApiController]
[Route("api/v1/auth")]
public sealed class AuthController(AuthenticationService authenticationService, ITokenService tokenService) : ControllerBase
{
    private static readonly TimeSpan AccessCookieLifetime = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan RefreshCookieLifetime = TimeSpan.FromDays(7);

    [AllowAnonymous]
    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken cancellationToken)
    {
        var (login, tokens) = await authenticationService.LoginAsync(
            request.Email, request.PayrollNumber, request.Password,
            Request.Headers.UserAgent.ToString(), GetClientIp(),
            cancellationToken);

        SetCookie("accessToken", tokens.AccessToken, AccessCookieLifetime);
        SetCookie("refreshToken", tokens.RefreshToken, RefreshCookieLifetime);

        return Ok(new
        {
            user = MapLoginUser(login.User, login.SelectedCompanyId),
            companies = login.Companies.Select(MapCompany),
            hasMultipleCompanies = login.Companies.Count > 1,
            passwordChangeRequired = login.User.PasswordChangeRequired,
            csrfToken = tokens.CsrfToken,
            expiresAt = tokens.ExpiresAt
        });
    }

    [AllowAnonymous]
    [HttpPost("refresh-token")]
    public async Task<IActionResult> RefreshToken(CancellationToken cancellationToken)
    {
        if (!Request.Cookies.TryGetValue("refreshToken", out var refreshToken) || string.IsNullOrWhiteSpace(refreshToken))
            throw new AuthException("Refresh token not found", 401);

        var tokens = await authenticationService.RefreshAsync(refreshToken, cancellationToken);
        SetCookie("accessToken", tokens.AccessToken, AccessCookieLifetime);
        return Ok(new { message = "Token refreshed successfully", expiresAt = tokens.ExpiresAt });
    }

    [AllowAnonymous]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        Request.Cookies.TryGetValue("refreshToken", out var refreshToken);
        await authenticationService.LogoutAsync(refreshToken, cancellationToken);
        ClearCookie("accessToken");
        ClearCookie("refreshToken");
        return Ok(new { message = "Logged out successfully" });
    }

    [Authorize]
    [HttpPost("select-company")]
    public async Task<IActionResult> SelectCompany([FromBody] JsonElement body, CancellationToken cancellationToken)
    {
        ValidateCsrf();
        var account = HttpContext.RequireAuthenticatedAccount();
        var companyId = ReadInteger(body, "companyId");
        var (selectedCompanyId, tokens) = await authenticationService.SelectCompanyAsync(
            account.Id, account.RoleId, companyId,
            Request.Headers.UserAgent.ToString(), GetClientIp(),
            cancellationToken);

        SetCookie("accessToken", tokens.AccessToken, AccessCookieLifetime);
        SetCookie("refreshToken", tokens.RefreshToken, RefreshCookieLifetime);
        return Ok(new
        {
            message = "Company selected successfully",
            companyId = selectedCompanyId,
            expiresAt = tokens.ExpiresAt
        });
    }

    [Authorize]
    [HttpGet("me")]
    public async Task<IActionResult> GetCurrentUser(CancellationToken cancellationToken)
    {
        var account = HttpContext.RequireAuthenticatedAccount();
        var outcome = await authenticationService.GetCurrentUserAsync(account.Id, cancellationToken);
        return Ok(new
        {
            user = MapCurrentUser(outcome.User),
            companies = outcome.Companies.Select(MapCompany),
            hasMultipleCompanies = outcome.Companies.Count > 1
        });
    }

    [Authorize]
    [HttpPut("profile")]
    public async Task<IActionResult> UpdateProfile([FromBody] JsonElement body, CancellationToken cancellationToken)
    {
        var account = HttpContext.RequireAuthenticatedAccount();
        var outcome = await authenticationService.UpdateProfileAsync(
            account.Id,
            account.RoleId,
            ParseProfileUpdate(body),
            cancellationToken);
        return Ok(new { message = "Profile updated successfully", user = outcome.User });
    }

    [Authorize]
    [HttpPut("change-password")]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        ValidateCsrf();
        var account = HttpContext.RequireAuthenticatedAccount();
        await authenticationService.ChangePasswordAsync(
            account.Id, request.OldPassword, request.NewPassword, request.ConfirmPassword, cancellationToken);
        return Ok(new { message = "Password changed successfully" });
    }

    private void ValidateCsrf()
    {
        if (!Request.Headers.TryGetValue("x-csrf-token", out var values) || string.IsNullOrWhiteSpace(values))
            throw new AuthException("CSRF token missing", 403);
        var account = HttpContext.RequireAuthenticatedAccount();
        if (!tokenService.VerifyCsrfToken(values.ToString(), account.Id))
            throw new AuthException("Invalid or expired CSRF token", 403);
    }

    private void SetCookie(string name, string value, TimeSpan lifetime)
    {
        Response.Cookies.Append(name, value, new CookieOptions
        {
            HttpOnly = true,
            Secure = IsProduction(),
            SameSite = SameSiteMode.Strict,
            MaxAge = lifetime,
            Path = "/"
        });
    }

    private void ClearCookie(string name)
    {
        Response.Cookies.Delete(name, new CookieOptions
        {
            HttpOnly = true,
            Secure = IsProduction(),
            SameSite = SameSiteMode.Strict,
            Path = "/"
        });
    }

    private bool IsProduction() =>
        string.Equals(Environment.GetEnvironmentVariable("NODE_ENV"), "production", StringComparison.OrdinalIgnoreCase) ||
        HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>().IsProduction();

    private string? GetClientIp()
    {
        var forwarded = Request.Headers["x-forwarded-for"].FirstOrDefault();
        return !string.IsNullOrWhiteSpace(forwarded)
            ? forwarded.Split(',')[0].Trim()
            : HttpContext.Connection.RemoteIpAddress?.ToString();
    }

    private static object MapLoginUser(UserAccount user, int selectedCompanyId) => new
    {
        id = user.Id,
        name = user.Name,
        email = user.Email,
        payroll_number = user.PayrollNumber,
        national_id = user.NationalId,
        position = user.Position,
        employment_date = user.EmploymentDate,
        manager_id = user.ManagerId,
        department_id = user.DepartmentId,
        company_id = selectedCompanyId,
        signature = user.Signature,
        role_id = user.RoleId,
        role = user.Role,
        permission_level = user.PermissionLevel,
        is_active = user.IsActive,
        managerial_level = user.ManagerialLevel,
        managerial_departments = ParseJson(user.ManagerialDepartmentsJson),
        requires_password_change = user.PasswordChangeRequired
    };

    private static object MapCurrentUser(UserProfile user) => new
    {
        id = user.Id,
        name = user.Name,
        email = user.Email,
        role = user.Role,
        role_id = user.RoleId,
        payroll_number = user.PayrollNumber,
        national_id = user.NationalId,
        phone_number = user.PhoneNumber,
        department_id = user.DepartmentId,
        position = user.Position,
        employment_date = user.EmploymentDate,
        manager_id = user.ManagerId,
        company_id = user.CompanyId,
        signature = user.Signature,
        requires_password_change = user.PasswordChangeRequired,
        is_primary = user.IsPrimary,
        managerial_level = user.ManagerialLevel,
        employee_managerial_level = user.EmployeeManagerialLevel,
        managerial_departments = ParseJson(user.ManagerialDepartmentsJson),
        assigned_manager_name = user.AssignedManagerName
    };

    private static object MapCompany(CompanyAccount company) => new
    {
        id = company.Id,
        name = company.Name,
        domain = company.Domain,
        logo_url = company.LogoUrl,
        is_primary = company.IsPrimary
    };

    private static JsonElement? ParseJson(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : JsonDocument.Parse(value).RootElement.Clone();

    private static int? ReadInteger(JsonElement body, string propertyName)
    {
        if (body.ValueKind != JsonValueKind.Object)
            throw new AuthException("Company ID is required", 400);
        if (!body.TryGetProperty(propertyName, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)) return number;
        if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out number)) return number;
        throw new AuthException("Company ID is required", 400);
    }

    private static ProfileUpdate ParseProfileUpdate(JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object)
            throw new AuthException("Invalid profile update", 400);
        bool Has(string key) => body.ValueKind == JsonValueKind.Object && body.TryGetProperty(key, out _);
        string? ReadString(string key) => Has(key) && body.GetProperty(key).ValueKind != JsonValueKind.Null
            ? body.GetProperty(key).GetString()
            : null;
        int? ReadInt(string key)
        {
            if (!Has(key) || body.GetProperty(key).ValueKind == JsonValueKind.Null) return null;
            var value = body.GetProperty(key);
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)) return number;
            if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out number)) return number;
            throw new AuthException("Department must be a valid ID", 400);
        }

        return new ProfileUpdate
        {
            Signature = ReadString("signature"),
            SignatureWasSet = Has("signature"),
            Name = ReadString("name"),
            Email = ReadString("email"),
            DepartmentId = ReadInt(Has("department_id") ? "department_id" : "department"),
            DepartmentIdWasSet = Has("department_id") || Has("department"),
            Position = ReadString("position"),
            PositionWasSet = Has("position"),
            NationalId = ReadString("national_id"),
            NationalIdWasSet = Has("national_id"),
            PhoneNumber = ReadString("phone_number"),
            PhoneNumberWasSet = Has("phone_number"),
            PayrollNumber = ReadString("payroll_number")
        };
    }

    public sealed class LoginRequest
    {
        [JsonPropertyName("email")]
        public string? Email { get; init; }

        [JsonPropertyName("payroll_number")]
        public string? PayrollNumber { get; init; }

        [JsonPropertyName("password")]
        public string? Password { get; init; }
    }

    public sealed class ChangePasswordRequest
    {
        [JsonPropertyName("oldPassword")]
        public string? OldPassword { get; init; }

        [JsonPropertyName("newPassword")]
        public string? NewPassword { get; init; }

        [JsonPropertyName("confirmPassword")]
        public string? ConfirmPassword { get; init; }
    }
}
