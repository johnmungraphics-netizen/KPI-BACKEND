namespace Kpi.Application.Auth;

public sealed record RefreshTokenClaims(int UserId, int RoleId, int? CompanyId);
