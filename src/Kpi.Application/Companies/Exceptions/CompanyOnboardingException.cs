namespace Kpi.Application.Companies;

public sealed class CompanyOnboardingException : Exception
{
    public CompanyOnboardingException(string message, int statusCode = 500) : base(message)
    {
        StatusCode = statusCode;
    }

    public CompanyOnboardingException(string message, Exception innerException, int statusCode = 500)
        : base(message, innerException)
    {
        StatusCode = statusCode;
    }

    public int StatusCode { get; }
}
