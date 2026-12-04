namespace Kpi.Application.Companies;

public interface ICompanyOnboardingRepository
{
    Task<CompanyOnboardingResult> CreateAsync(CompanyOnboardingCommand command, CancellationToken cancellationToken);
}
