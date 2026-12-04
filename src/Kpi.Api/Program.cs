using System.Text;
using Kpi.Application.Auth;
using Kpi.Application.Companies;
using Kpi.Infrastructure.Auth;
using Kpi.Infrastructure.Companies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);

var connectionString = GetConnectionString(builder.Configuration);
var tokenService = new JwtTokenService(builder.Configuration);
var accessSecret = builder.Configuration["JWT_SECRET"]!;

builder.Services.AddSingleton(NpgsqlDataSource.Create(connectionString));
builder.Services.AddScoped<IAuthenticationRepository, PostgresAuthenticationRepository>();
builder.Services.AddScoped<ICompanyOnboardingRepository, PostgresCompanyOnboardingRepository>();
builder.Services.AddScoped<IBulkUserImportRepository, PostgresBulkUserImportRepository>();
builder.Services.AddSingleton<IEmployeeSpreadsheetReader, ExcelEmployeeSpreadsheetReader>();
builder.Services.AddScoped<IPasswordHasher, BcryptPasswordHasher>();
builder.Services.AddSingleton<ITokenService>(tokenService);
builder.Services.AddScoped<AuthenticationService>();
builder.Services.AddScoped(serviceProvider => new CompanyOnboardingService(
    serviceProvider.GetRequiredService<ICompanyOnboardingRepository>(),
    serviceProvider.GetRequiredService<IPasswordHasher>(),
    builder.Configuration["DEFAULT_EMPLOYEE_PASSWORD"]));
builder.Services.AddScoped(serviceProvider => new BulkUserImportService(
    serviceProvider.GetRequiredService<IEmployeeSpreadsheetReader>(),
    serviceProvider.GetRequiredService<IBulkUserImportRepository>(),
    serviceProvider.GetRequiredService<IPasswordHasher>(),
    builder.Configuration["DEFAULT_EMPLOYEE_PASSWORD"]));
builder.Services.AddControllers();

var allowedOrigins = new[]
{
    builder.Configuration["CORS_ORIGIN"],
    builder.Configuration["FRONTEND_URL"],
    "http://localhost:5173",
    "http://localhost:3000"
}.OfType<string>().Where(origin => !string.IsNullOrWhiteSpace(origin)).ToArray();
builder.Services.AddCors(options => options.AddPolicy("LiveBackendCompatibility", policy =>
{
    if (allowedOrigins.Contains("*", StringComparer.Ordinal))
        policy.SetIsOriginAllowed(_ => true);
    else
        policy.WithOrigins(allowedOrigins);

    policy.AllowCredentials()
        .WithMethods("GET", "POST", "PUT", "DELETE", "PATCH", "OPTIONS")
        .WithHeaders("Content-Type", "Authorization", "X-Requested-With", "x-csrf-token");
}));

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = false,
            ValidateAudience = false,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(accessSecret)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero
        };
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                if (context.Request.Cookies.TryGetValue("accessToken", out var cookieToken))
                    context.Token = cookieToken;
                return Task.CompletedTask;
            },
            OnChallenge = async context =>
            {
                context.HandleResponse();
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.ContentType = "application/json";
                var message = context.AuthenticateFailure switch
                {
                    SecurityTokenExpiredException => "Token expired",
                    SecurityTokenException => "Invalid token",
                    _ => "Access token required"
                };
                await context.Response.WriteAsJsonAsync(new { error = message });
            }
        };
    });

builder.Services.AddAuthorization();

var app = builder.Build();
app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseCors("LiveBackendCompatibility");
app.UseAuthentication();
app.UseMiddleware<AuthenticatedAccountMiddleware>();
app.UseAuthorization();
app.MapControllers();
app.Run();

static string GetConnectionString(IConfiguration configuration)
{
    var configured = configuration.GetConnectionString("Kpi");
    if (!string.IsNullOrWhiteSpace(configured)) return configured;

    var databaseUrl = configuration["DATABASE_URL"];
    if (!string.IsNullOrWhiteSpace(databaseUrl))
    {
        var uri = new Uri(databaseUrl);
        var userInfo = uri.UserInfo.Split(':', 2);
        return new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.IsDefaultPort ? 5432 : uri.Port,
            Database = uri.AbsolutePath.TrimStart('/'),
            Username = Uri.UnescapeDataString(userInfo[0]),
            Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : string.Empty,
            SslMode = uri.Query.Contains("sslmode=require", StringComparison.OrdinalIgnoreCase)
                ? SslMode.Require
                : SslMode.Prefer
        }.ConnectionString;
    }

    var builder = new NpgsqlConnectionStringBuilder
    {
        Host = Required(configuration["DB_HOST"], "DB_HOST"),
        Port = int.TryParse(configuration["DB_PORT"], out var port) ? port : 5432,
        Database = Required(configuration["DB_NAME"], "DB_NAME"),
        Username = Required(configuration["DB_USER"], "DB_USER"),
        Password = Required(configuration["DB_PASSWORD"], "DB_PASSWORD")
    };
    if (configuration["DB_SSL"] == "true") builder.SslMode = SslMode.Require;
    return builder.ConnectionString;
}

static string Required(string? value, string settingName) =>
    !string.IsNullOrWhiteSpace(value)
        ? value
        : throw new InvalidOperationException($"Required database setting {settingName} is missing.");
