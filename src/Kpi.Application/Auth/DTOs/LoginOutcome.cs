using Kpi.Domain.Auth;

namespace Kpi.Application.Auth;

public sealed record LoginOutcome(UserAccount User, IReadOnlyList<CompanyAccount> Companies, int SelectedCompanyId);
