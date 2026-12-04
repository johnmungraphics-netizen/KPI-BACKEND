namespace Kpi.Application.Auth;

public sealed record ProfileUpdateOutcome(IReadOnlyDictionary<string, object?> User);
