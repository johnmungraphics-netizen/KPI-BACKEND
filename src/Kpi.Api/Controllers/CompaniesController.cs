using Kpi.Application.Companies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kpi.Api.Controllers;

[ApiController]
[Route("api/v1/companies")]
public sealed class CompaniesController(
    CompanyOnboardingService onboardingService,
    BulkUserImportService bulkUserImportService,
    ILogger<CompaniesController> logger) : ControllerBase
{
    [Authorize]
    [HttpPost("create")]
    public async Task<IActionResult> Create(
        [FromBody] CompanyOnboardingRequestDto request,
        CancellationToken cancellationToken)
    {
        var account = HttpContext.RequireAuthenticatedAccount();
        if (account.RoleId != 1)
            return StatusCode(StatusCodes.Status403Forbidden, new { error = "Insufficient permissions" });

        try
        {
            var result = await onboardingService.CreateAsync(MapRequest(request), account.Id, cancellationToken);
            return StatusCode(StatusCodes.Status201Created, new
            {
                success = true,
                message = "Company onboarded successfully",
                data = new
                {
                    companyId = result.CompanyId,
                    company = result.Company,
                    departments = result.Departments,
                    hrUsers = result.HrUsers,
                    managers = result.Managers,
                    employees = result.Employees
                }
            });
        }
        catch (CompanyOnboardingException exception)
        {
            return StatusCode(exception.StatusCode, new { success = false, error = exception.Message });
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Company onboarding failed for user {UserId}", account.Id);
            return StatusCode(StatusCodes.Status500InternalServerError, new
            {
                success = false,
                error = exception.Message
            });
        }
    }

    [Authorize]
    [HttpPost("{companyId:int}/bulk-upload-users")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> BulkUploadUsers(
        int companyId,
        [FromForm] IFormFile? file,
        CancellationToken cancellationToken)
    {
        var account = HttpContext.RequireAuthenticatedAccount();
        if (account.RoleId is not (1 or 3))
            return StatusCode(StatusCodes.Status403Forbidden, new { error = "Insufficient permissions" });

        if (file is null)
        {
            return BadRequest(new
            {
                success = false,
                message = "Excel file is required"
            });
        }

        if (file.Length > 10 * 1024 * 1024)
            return StatusCode(500, new { success = false, error = "File too large" });

        var validMimeType = file.ContentType is
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" or
            "application/vnd.ms-excel";
        var validExtension = file.FileName.EndsWith(".xlsx", StringComparison.Ordinal) ||
                             file.FileName.EndsWith(".xls", StringComparison.Ordinal);
        if (!validMimeType && !validExtension)
            return StatusCode(500, new { success = false, error = "Only Excel files (.xlsx, .xls) are allowed" });

        try
        {
            await using var memory = new MemoryStream();
            await file.CopyToAsync(memory, cancellationToken);
            var result = await bulkUserImportService.ImportAsync(companyId, memory.ToArray(), cancellationToken);
            return Ok(new
            {
                success = true,
                message = $"Successfully imported {result.Imported} users. Skipped {result.Skipped} users.",
                data = new
                {
                    imported = result.Imported,
                    skipped = result.Skipped,
                    total = result.Total,
                    errors = result.Errors
                }
            });
        }
        catch (CompanyOnboardingException exception)
        {
            return StatusCode(exception.StatusCode, new { success = false, error = exception.Message });
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Bulk user upload failed for company {CompanyId}", companyId);
            return StatusCode(500, new { success = false, error = exception.Message });
        }
    }

    private static Kpi.Application.Companies.CompanyOnboardingRequest MapRequest(CompanyOnboardingRequestDto request) =>
        new()
        {
            CompanyName = request.CompanyName,
            Name = request.Name,
            CompanyDomain = request.CompanyDomain,
            Domain = request.Domain,
            Departments = request.Departments,
            HrUsers = request.HrUsers?.Select(MapPerson).ToArray(),
            Managers = request.Managers?.Select(manager => new OnboardingManagerInput
            {
                Name = manager.Name,
                Email = manager.Email,
                Password = manager.Password,
                PayrollNumber = manager.PayrollNumber,
                Departments = manager.Departments,
                ManagerialLevel = manager.ManagerialLevel.HasValue
                    ? manager.ManagerialLevel.Value.Clone()
                    : null
            }).ToArray(),
            Employees = request.Employees?.Select(employee => new OnboardingEmployeeInput
            {
                Name = employee.Name,
                Email = employee.Email,
                PayrollNumber = employee.PayrollNumber,
                NationalId = employee.NationalId,
                Department = employee.Department,
                Position = employee.Position,
                EmploymentDate = employee.EmploymentDate
            }).ToArray(),
            HrEmail = request.HrEmail,
            HrName = request.HrName,
            HrPassword = request.HrPassword,
            HrPayrollNumber = request.HrPayrollNumber
        };

    private static OnboardingPersonInput MapPerson(OnboardingPersonDto person) => new()
    {
        Name = person.Name,
        Email = person.Email,
        Password = person.Password,
        PayrollNumber = person.PayrollNumber
    };
}
