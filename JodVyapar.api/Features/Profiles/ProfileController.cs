using JodVyapar.Api.Common;
using JodVyapar.Api.Features.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JodVyapar.Api.Features.Profiles;

/// <summary>The signed-in user's own profile and roles. There are no public profiles. All endpoints need a token.</summary>
[ApiController]
[Authorize]
[Route(ApiRoutes.Prefix + "/profile")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
public sealed class ProfileController(ProfileService profileService) : ControllerBase
{
    /// <summary>The signed-in user's full profile: roles, email, mobile, GSTIN, about and verification flags.</summary>
    [HttpGet("me")]
    [ProducesResponseType<MyProfileDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMe(CancellationToken cancellationToken)
    {
        if (User.GetUserId() is not { } userId)
        {
            return Unauthorized();
        }

        var profile = await profileService.GetMyProfileAsync(userId, cancellationToken);
        return profile is null ? Unauthorized() : Ok(profile);
    }

    /// <summary>Updates name and company details. Email and roles cannot be changed here.</summary>
    [HttpPut("me")]
    [ProducesResponseType<MyProfileDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> UpdateMe(UpdateProfileRequest request, CancellationToken cancellationToken)
    {
        if (User.GetUserId() is not { } userId)
        {
            return Unauthorized();
        }

        var profile = await profileService.UpdateMyProfileAsync(userId, request, cancellationToken);
        return profile is null ? Unauthorized() : Ok(profile);
    }

    /// <summary>
    /// Adds the Buyer or Seller role and returns a new token carrying it (use it from now on).
    /// Adding a role the user already holds is harmless. Admin cannot be added; roles cannot be removed.
    /// </summary>
    [HttpPost("me/roles")]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> AddRole(AddRoleRequest request, CancellationToken cancellationToken)
    {
        if (User.GetUserId() is not { } userId)
        {
            return Unauthorized();
        }

        var result = await profileService.AddRoleAsync(userId, request, cancellationToken);
        switch (result.Status)
        {
            case AddRoleStatus.UserNotFound:
                return Unauthorized();

            case AddRoleStatus.CompanyProfileRequired:
                ModelState.AddModelError("role", "Please add your company details to your profile first.");
                var problem = ProblemDetailsFactory.CreateValidationProblemDetails(HttpContext, ModelState);
                problem.Extensions["code"] = ProfileErrorCodes.CompanyProfileRequired;
                return BadRequest(problem);

            default:
                return Ok(result.Response);
        }
    }
}
