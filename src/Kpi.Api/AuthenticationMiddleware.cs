using System.Security.Claims;
using Kpi.Application.Auth;
using Kpi.Domain.Auth;

public sealed class AuthenticatedAccountMiddleware(RequestDelegate next)
{
    public const string AccountItemKey = "AuthenticatedAccount";

    public async Task InvokeAsync(HttpContext context, AuthenticationService authenticationService)
    {
        if (context.User.Identity?.IsAuthenticated == true)
        {
            if (context.User.FindFirstValue("type") != "access")
            {
                await WriteFailure(context, StatusCodes.Status401Unauthorized, "Invalid token type");
                return;
            }

            var userIdValue = context.User.FindFirstValue("userId");
            if (!int.TryParse(userIdValue, out var userId))
            {
                await WriteFailure(context, StatusCodes.Status401Unauthorized, "Invalid token payload: missing user id");
                return;
            }

            var companyValue = context.User.FindFirstValue("companyId");
            int? companyId = int.TryParse(companyValue, out var parsedCompanyId) ? parsedCompanyId : null;
            try
            {
                var account = await authenticationService.ValidateSessionAsync(userId, companyId, context.RequestAborted);
                context.Items[AccountItemKey] = account;
            }
            catch (AuthException exception)
            {
                await WriteFailure(context, exception.StatusCode, exception.Message);
                return;
            }
        }

        await next(context);
    }

    private static async Task WriteFailure(HttpContext context, int statusCode, string message)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(new { error = message });
    }
}

public sealed class ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (AuthException exception)
        {
            if (context.Response.HasStarted) throw;
            context.Response.StatusCode = exception.StatusCode;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsJsonAsync(new { message = exception.Message });
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Unhandled request failure for {Method} {Path}", context.Request.Method, context.Request.Path);
            if (context.Response.HasStarted) throw;
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsJsonAsync(new { message = "Internal server error" });
        }
    }
}

public static class AuthenticatedAccountExtensions
{
    public static AuthenticatedAccount RequireAuthenticatedAccount(this HttpContext context) =>
        context.Items.TryGetValue(AuthenticatedAccountMiddleware.AccountItemKey, out var value) &&
        value is AuthenticatedAccount account
            ? account
            : throw new AuthException("Authentication required", StatusCodes.Status401Unauthorized);
}
