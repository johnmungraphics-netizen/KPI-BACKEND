using Kpi.Application.Auth;

namespace Kpi.Infrastructure.Auth;

public sealed class BcryptPasswordHasher : IPasswordHasher
{
    public bool Verify(string password, string passwordHash) =>
        !string.IsNullOrWhiteSpace(passwordHash) && BCrypt.Net.BCrypt.Verify(password, passwordHash);

    public string Hash(string password) => BCrypt.Net.BCrypt.HashPassword(password, workFactor: 10);
}
