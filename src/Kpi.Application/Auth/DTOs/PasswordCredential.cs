namespace Kpi.Application.Auth;

public sealed record PasswordCredential(bool UserExists, string? PasswordHash);
