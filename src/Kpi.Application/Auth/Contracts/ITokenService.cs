namespace Kpi.Application.Auth;

public interface ITokenService
{
    string CreateAccessToken(int userId, int roleId, int? companyId);
    string CreateRefreshToken(int userId, int roleId, int? companyId);
    string CreateCsrfToken(int userId);
    bool VerifyCsrfToken(string token, int userId);
    bool TryReadRefreshToken(string token, out RefreshTokenClaims claims);
    string HashToken(string token);
    DateTime GetRefreshTokenExpiry();
}
