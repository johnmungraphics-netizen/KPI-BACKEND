using System.IdentityModel.Tokens.Jwt;
using System.Security.Cryptography;
using System.Text;
using Kpi.Application.Auth;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace Kpi.Infrastructure.Auth;

public sealed class JwtTokenService(IConfiguration configuration) : ITokenService
{
    private readonly string _accessSecret = RequiredSecret(configuration["JWT_SECRET"], "JWT_SECRET");
    private readonly string _refreshSecret = RequiredSecret(configuration["JWT_REFRESH_SECRET"], "JWT_REFRESH_SECRET");
    private readonly string _csrfSecret = RequiredSecret(configuration["CSRF_SECRET"], "CSRF_SECRET");
    private readonly TimeSpan _accessLifetime = ParseLifetime(configuration["ACCESS_TOKEN_EXPIRY"], TimeSpan.FromMinutes(15));
    private readonly TimeSpan _refreshLifetime = ParseLifetime(configuration["REFRESH_TOKEN_EXPIRY"], TimeSpan.FromDays(7));

    public string CreateAccessToken(int userId, int roleId, int? companyId) =>
        CreateToken(_accessSecret, userId, roleId, companyId, "access", _accessLifetime);

    public string CreateRefreshToken(int userId, int roleId, int? companyId) =>
        CreateToken(_refreshSecret, userId, roleId, companyId, "refresh", _refreshLifetime);

    public string CreateCsrfToken(int userId)
    {
        var now = DateTimeOffset.UtcNow;
        var payload = new JwtPayload
        {
            ["userId"] = userId,
            ["type"] = "csrf",
            ["nonce"] = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(),
            ["iat"] = now.ToUnixTimeSeconds(),
            ["exp"] = now.AddHours(24).ToUnixTimeSeconds()
        };
        return WriteToken(_csrfSecret, payload);
    }

    public bool VerifyCsrfToken(string token, int userId)
    {
        try
        {
            var principal = ValidateToken(token, _csrfSecret);
            return principal.FindFirst("type")?.Value == "csrf" &&
                   int.TryParse(principal.FindFirst("userId")?.Value, out var tokenUserId) &&
                   tokenUserId == userId;
        }
        catch (Exception exception) when (exception is SecurityTokenException or ArgumentException)
        {
            return false;
        }
    }

    public bool TryReadRefreshToken(string token, out RefreshTokenClaims claims)
    {
        claims = default!;
        try
        {
            var principal = ValidateToken(token, _refreshSecret);
            if (principal.FindFirst("type")?.Value != "refresh" ||
                !int.TryParse(principal.FindFirst("userId")?.Value, out var userId) ||
                !int.TryParse(principal.FindFirst("roleId")?.Value, out var roleId))
            {
                return false;
            }

            var companyValue = principal.FindFirst("companyId")?.Value;
            int? companyId = int.TryParse(companyValue, out var parsedCompanyId) ? parsedCompanyId : null;
            claims = new RefreshTokenClaims(userId, roleId, companyId);
            return true;
        }
        catch (Exception exception) when (exception is SecurityTokenException or ArgumentException)
        {
            return false;
        }
    }

    public string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    public DateTime GetRefreshTokenExpiry() => DateTime.UtcNow.AddDays(7);

    private static string CreateToken(string secret, int userId, int roleId, int? companyId, string type, TimeSpan lifetime)
    {
        var now = DateTimeOffset.UtcNow;
        var payload = new JwtPayload
        {
            ["userId"] = userId,
            ["roleId"] = roleId,
            ["companyId"] = companyId,
            ["type"] = type,
            ["iat"] = now.ToUnixTimeSeconds(),
            ["exp"] = now.Add(lifetime).ToUnixTimeSeconds()
        };
        return WriteToken(secret, payload);
    }

    private static string WriteToken(string secret, JwtPayload payload)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(new JwtHeader(credentials), payload));
    }

    private static System.Security.Claims.ClaimsPrincipal ValidateToken(string token, string secret)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret));
        var validation = new TokenValidationParameters
        {
            ValidateIssuer = false,
            ValidateAudience = false,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = key,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero,
            NameClaimType = "userId",
            RoleClaimType = "role"
        };
        return new JwtSecurityTokenHandler().ValidateToken(token, validation, out _);
    }

    private static string RequiredSecret(string? value, string variableName) =>
        !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidOperationException($"Required authentication setting {variableName} is missing.");

    private static TimeSpan ParseLifetime(string? value, TimeSpan fallback)
    {
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        var suffix = char.ToLowerInvariant(value[^1]);
        if (!double.TryParse(value[..^1], System.Globalization.CultureInfo.InvariantCulture, out var amount) || amount <= 0)
            throw new InvalidOperationException($"Invalid token lifetime value: {value}");
        return suffix switch
        {
            's' => TimeSpan.FromSeconds(amount),
            'm' => TimeSpan.FromMinutes(amount),
            'h' => TimeSpan.FromHours(amount),
            'd' => TimeSpan.FromDays(amount),
            _ => throw new InvalidOperationException($"Invalid token lifetime value: {value}")
        };
    }
}
