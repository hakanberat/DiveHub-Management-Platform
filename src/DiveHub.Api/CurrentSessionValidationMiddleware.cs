using System.Security.Claims;
using DiveHub.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace DiveHub.Api;

public sealed class CurrentSessionValidationMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(
        HttpContext context,
        UserManager<ApplicationUser> users,
        IOptions<IdentityOptions> identityOptions)
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            await next(context);
            return;
        }

        var id = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        var user = Guid.TryParse(id, out var userId)
            ? await users.FindByIdAsync(userId.ToString())
            : null;

        var stampType = identityOptions.Value.ClaimsIdentity.SecurityStampClaimType;
        var presentedStamp = context.User.FindFirstValue(stampType);
        var currentStamp = user is null ? null : await users.GetSecurityStampAsync(user);

        var claimRoleType = (context.User.Identity as ClaimsIdentity)?.RoleClaimType
            ?? ClaimTypes.Role;
        var presentedRoles = context.User.FindAll(claimRoleType)
            .Select(x => x.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var currentRoles = user is null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : (await users.GetRolesAsync(user)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (user is null || !user.IsActive || string.IsNullOrWhiteSpace(presentedStamp) ||
            !string.Equals(presentedStamp, currentStamp, StringComparison.Ordinal) ||
            !presentedRoles.SetEquals(currentRoles))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            context.Response.Headers.WWWAuthenticate = "Bearer";
            return;
        }

        await next(context);
    }
}
