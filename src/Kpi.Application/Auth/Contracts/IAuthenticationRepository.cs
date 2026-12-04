using Kpi.Domain.Auth;

namespace Kpi.Application.Auth;

public interface IAuthenticationRepository
{
    Task<UserAccount?> FindUserForLoginAsync(string email, string payrollNumber, CancellationToken cancellationToken);
    Task<IReadOnlyList<CompanyAccount>> GetLoginCompaniesAsync(int userId, int roleId, int fallbackCompanyId, CancellationToken cancellationToken);
    Task<AuthenticatedAccount?> GetAuthenticatedAccountAsync(int userId, CancellationToken cancellationToken);
    Task<bool> HasCompanyAccessAsync(int userId, int companyId, CancellationToken cancellationToken);
    Task<bool> IsRefreshTokenActiveAsync(string tokenHash, CancellationToken cancellationToken);
    Task StoreRefreshTokenAsync(int userId, string tokenHash, DateTime expiresAt, string? userAgent, string? ipAddress, CancellationToken cancellationToken);
    Task RevokeRefreshTokenAsync(string tokenHash, CancellationToken cancellationToken);
    Task<UserProfile?> GetUserProfileAsync(int userId, CancellationToken cancellationToken);
    Task<IReadOnlyList<CompanyAccount>> GetUserCompaniesAsync(int userId, CancellationToken cancellationToken);
    Task UpdateProfileAsync(int userId, IReadOnlyDictionary<string, object?> fields, CancellationToken cancellationToken);
    Task<IReadOnlyDictionary<string, object?>?> GetUpdatedProfileAsync(int userId, CancellationToken cancellationToken);
    Task<PasswordCredential?> GetPasswordCredentialAsync(int userId, CancellationToken cancellationToken);
    Task UpdatePasswordAsync(int userId, string passwordHash, CancellationToken cancellationToken);
}
