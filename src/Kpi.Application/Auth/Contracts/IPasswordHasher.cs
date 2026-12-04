namespace Kpi.Application.Auth;

public interface IPasswordHasher
{
    bool Verify(string password, string passwordHash);
    string Hash(string password, int workFactor = 10);
}
