using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using SocialNetwork.Infrastructure.Persistence;

namespace SocialNetwork.Api.Authorization;

public sealed record GlobalRoleRequirement(string MinimumRole) : IAuthorizationRequirement;

public sealed class GlobalRoleHandler(AppDbContext db) : AuthorizationHandler<GlobalRoleRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, GlobalRoleRequirement requirement)
    {
        var subject = context.User.FindFirstValue("sub");
        if (!Guid.TryParse(subject, out var userId)) return;
        var role = await db.Users.AsNoTracking().Where(x => x.Id == userId && x.IsActive)
            .Select(x => x.GlobalRole).SingleOrDefaultAsync();
        var allowed = requirement.MinimumRole == "MODERATOR"
            ? role is "MODERATOR" or "ADMIN"
            : role == "ADMIN";
        if (allowed) context.Succeed(requirement);
    }
}

public sealed class AccountSuspensionMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, AppDbContext db)
    {
        if (context.User.Identity?.IsAuthenticated == true
            && Guid.TryParse(context.User.FindFirstValue("sub"), out var userId)
            && !await db.Users.AsNoTracking().AnyAsync(x => x.Id == userId && x.IsActive
                && (x.SuspendedUntil == null || x.SuspendedUntil <= DateTime.UtcNow)))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new { message = "This account is inactive or temporarily suspended." });
            return;
        }
        await next(context);
    }
}
