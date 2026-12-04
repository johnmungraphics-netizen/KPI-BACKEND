namespace Kpi.Application.Auth;

public sealed record IssuedTokens(string AccessToken, string RefreshToken, string CsrfToken, long ExpiresAt);
