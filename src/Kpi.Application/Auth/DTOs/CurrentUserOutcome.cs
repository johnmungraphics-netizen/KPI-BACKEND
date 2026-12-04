using Kpi.Domain.Auth;

namespace Kpi.Application.Auth;

public sealed record CurrentUserOutcome(UserProfile User, IReadOnlyList<CompanyAccount> Companies);
