using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SocialNetwork.Domain.Moderation.Entities;
using SocialNetwork.Infrastructure.Persistence;

namespace SocialNetwork.Api.Controllers;

[ApiController, Authorize(Policy = "GlobalAdmin"), Route("api/admin/users")]
public sealed class GlobalRolesController(AppDbContext db) : ControllerBase
{
    public sealed record SetModeratorRequest(bool IsModerator);

    [HttpPut("{userId:guid}/moderator")]
    public async Task<IActionResult> SetModerator(Guid userId, SetModeratorRequest request, CancellationToken ct)
    {
        var user = await db.Users.SingleOrDefaultAsync(x => x.Id == userId, ct);
        if (user is null) return NotFound();
        if (user.GlobalRole == "ADMIN") return Conflict("Administrator roles are managed through deployment operations.");
        var next = request.IsModerator ? "MODERATOR" : "USER";
        if (user.GlobalRole == next) return NoContent();
        if (!Guid.TryParse(User.FindFirstValue("sub"), out var actorId)) return Forbid();
        var previous = user.GlobalRole; user.GlobalRole = next; user.UpdatedAt = DateTime.UtcNow;
        db.GlobalRoleChanges.Add(new GlobalRoleChange { ActorId = actorId, TargetUserId = userId, PreviousRole = previous, NewRole = next });
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpGet("{userId:guid}/role-history")]
    public async Task<IActionResult> History(Guid userId, CancellationToken ct)
    {
        if (!await db.Users.AnyAsync(x => x.Id == userId, ct)) return NotFound();
        return Ok(await db.GlobalRoleChanges.AsNoTracking().Where(x => x.TargetUserId == userId)
            .OrderByDescending(x => x.CreatedAt).Select(x => new { x.Id, x.ActorId, x.PreviousRole, x.NewRole, x.CreatedAt }).ToListAsync(ct));
    }
}
