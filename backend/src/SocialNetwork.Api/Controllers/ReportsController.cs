using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using SocialNetwork.Domain.Moderation.Entities;
using SocialNetwork.Application.Notifications;
using SocialNetwork.Application.Content.Posts.Interfaces;
using SocialNetwork.Application.Common.Exceptions;
using SocialNetwork.Application.Common.Realtime;
using SocialNetwork.Infrastructure.Persistence;

namespace SocialNetwork.Api.Controllers;

[ApiController]
[Route("api")]
public sealed class ReportsController(AppDbContext db, INotificationService notifications, IPostAccessService postAccess, IRealtimeAccessRevoker realtime) : ControllerBase
{
    private static readonly string[] TargetTypes = ["USER", "POST", "COMMENT", "ROOM_MESSAGE", "DIRECT_MESSAGE"];
    private Guid UserId => Guid.Parse(User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public sealed record CreateReport(string TargetType, Guid TargetId, string Reason, string? Description);
    public sealed record AssignReport(Guid? ModeratorId);
    public sealed record UpdateReport(string Status, string? ResolutionDetails);
    public sealed record ReportNote(string Note);
    public sealed record ModerationActionRequest(string ActionType, string Reason, int? DurationHours = null);

    [Authorize, EnableRateLimiting("report-create"), HttpPost("reports")]
    public async Task<IActionResult> Create(CreateReport request, CancellationToken ct)
    {
        var type = request.TargetType?.Trim().ToUpperInvariant();
        var reason = request.Reason?.Trim().ToUpperInvariant();
        if (type is null || !TargetTypes.Contains(type) || request.TargetId == Guid.Empty || string.IsNullOrWhiteSpace(reason) || reason.Length > 100 || (request.Description?.Length ?? 0) > 2000)
            return BadRequest("Invalid report data.");
        var reporter = UserId;
        if (!await TargetExists(type, request.TargetId, ct)) return NotFound("Report target not found.");
        if (type == "USER" && request.TargetId == reporter) return BadRequest("You cannot report your own account.");
        var since = DateTime.UtcNow.AddHours(-1);
        if (await db.Reports.CountAsync(x => x.ReporterId == reporter && x.CreatedAt >= since, ct) >= 10) return StatusCode(429, "Report limit reached.");
        if (await db.Reports.AnyAsync(x => x.ReporterId == reporter && x.TargetType == type && x.TargetId == request.TargetId && (x.Status == "PENDING" || x.Status == "UNDER_REVIEW" || x.Status == "ESCALATED"), ct)) return Conflict("An active report for this target already exists.");
        var row = new Report { ReporterId = reporter, TargetType = type, TargetId = request.TargetId, Reason = reason, Description = request.Description?.Trim(), CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
        db.Reports.Add(row); await db.SaveChangesAsync(ct);
        return Created($"/api/reports/my/{row.Id}", new { row.Id, row.TargetType, row.TargetId, row.Reason, row.Status, row.CreatedAt, row.UpdatedAt });
    }

    [Authorize, HttpGet("reports/my")]
    public async Task<IActionResult> Mine([FromQuery] int page = 1, [FromQuery] int pageSize = 25, CancellationToken ct = default)
    {
        page = Math.Max(page, 1); pageSize = Math.Clamp(pageSize, 1, 100);
        var q = db.Reports.AsNoTracking().Where(x => x.ReporterId == UserId);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(x => x.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new { x.Id, x.TargetType, x.TargetId, x.Reason, x.Status, x.CreatedAt, x.UpdatedAt }).ToListAsync(ct);
        return Ok(new { rows, page, pageSize, total });
    }

    [Authorize, HttpGet("reports/my/{reportId:guid}")]
    public async Task<IActionResult> MineOne(Guid reportId, CancellationToken ct) =>
        await db.Reports.AsNoTracking().Where(x => x.Id == reportId && x.ReporterId == UserId)
            .Select(x => new { x.Id, x.TargetType, x.TargetId, x.Reason, x.Status, x.CreatedAt, x.UpdatedAt })
            .SingleOrDefaultAsync(ct) is { } item ? Ok(item) : NotFound();

    [Authorize(Policy = "Moderation"), HttpGet("moderation/reports")]
    public async Task<IActionResult> List([FromQuery] string? status, [FromQuery] string? category, [FromQuery] string? targetType, [FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] int page = 1, [FromQuery] int pageSize = 25, CancellationToken ct = default)
    {
        page = Math.Max(page, 1); pageSize = Math.Clamp(pageSize, 1, 100);
        var q = db.Reports.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status.ToUpper());
        if (!string.IsNullOrWhiteSpace(category)) q = q.Where(x => x.Reason == category.ToUpper());
        if (!string.IsNullOrWhiteSpace(targetType)) q = q.Where(x => x.TargetType == targetType.ToUpper());
        if (from.HasValue) q = q.Where(x => x.CreatedAt >= from.Value);
        if (to.HasValue) q = q.Where(x => x.CreatedAt <= to.Value);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(x => x.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new { x.Id, x.TargetType, x.TargetId, x.Reason, x.Description, x.Status, x.AssignedModeratorId, x.ResolutionDetails, x.CreatedAt, x.UpdatedAt }).ToListAsync(ct);
        return Ok(new { rows, page, pageSize, total });
    }

    [Authorize(Policy = "Moderation"), HttpGet("moderation/reports/{reportId:guid}")]
    public async Task<IActionResult> Detail(Guid reportId, CancellationToken ct)
    {
        var report = await db.Reports.AsNoTracking().Where(x => x.Id == reportId)
            .Select(x => new { x.Id, x.TargetType, x.TargetId, x.Reason, x.Description, x.Status, x.AssignedModeratorId, x.ResolutionDetails, x.CreatedAt, x.UpdatedAt })
            .SingleOrDefaultAsync(ct);
        if (report is null) return NotFound();
        var actions = await db.ModerationActions.AsNoTracking().Where(x => x.ReportId == reportId)
            .OrderBy(x => x.CreatedAt).Select(x => new { x.Id, x.ModeratorId, x.ActionType, x.Note, x.PreviousState, x.NewState, x.CreatedAt }).ToListAsync(ct);
        var actor = UserId;
        var isAdmin = await db.Users.AsNoTracking().AnyAsync(x => x.Id == actor && x.IsActive && x.GlobalRole == "ADMIN", ct);
        var mayInspectPrivateContent = isAdmin || report.AssignedModeratorId == actor;
        string? content = report.TargetType switch
        {
            "POST" => await db.Posts.Where(x => x.Id == report.TargetId).Select(x => x.Content).SingleOrDefaultAsync(ct),
            "COMMENT" => await db.Comments.Where(x => x.Id == report.TargetId).Select(x => x.Content).SingleOrDefaultAsync(ct),
            "ROOM_MESSAGE" when mayInspectPrivateContent => await db.RoomMessages.Where(x => x.Id == report.TargetId).Select(x => x.Content).SingleOrDefaultAsync(ct),
            "DIRECT_MESSAGE" when mayInspectPrivateContent => await db.DirectMessages.Where(x => x.Id == report.TargetId).Select(x => x.Content).SingleOrDefaultAsync(ct),
            _ => null
        };
        return Ok(new { report, targetContent = content, actions });
    }

    [Authorize(Policy = "Moderation"), HttpPatch("moderation/reports/{reportId:guid}/assign")]
    public async Task<IActionResult> Assign(Guid reportId, AssignReport request, CancellationToken ct)
    {
        var report = await db.Reports.SingleOrDefaultAsync(x => x.Id == reportId, ct); if (report is null) return NotFound();
        var actor = UserId; if (request.ModeratorId.HasValue && request.ModeratorId.Value != actor) return Forbid();
        report.AssignedModeratorId = request.ModeratorId ?? actor; report.UpdatedAt = DateTime.UtcNow;
        db.ModerationActions.Add(Audit(report, actor, "ASSIGNED", null, report.AssignedModeratorId.ToString())); await db.SaveChangesAsync(ct); return Ok();
    }

    [Authorize(Policy = "Moderation"), HttpPatch("moderation/reports/{reportId:guid}/status")]
    public async Task<IActionResult> ChangeStatus(Guid reportId, UpdateReport request, CancellationToken ct)
    {
        var status = request.Status?.Trim().ToUpperInvariant();
        if (status is not ("UNDER_REVIEW" or "RESOLVED" or "DISMISSED" or "ESCALATED")) return BadRequest("Unsupported status.");
        if ((request.ResolutionDetails?.Length ?? 0) > 2000) return BadRequest("Resolution details too long.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var report = await db.Reports.FromSqlInterpolated($"SELECT * FROM \"Reports\" WHERE \"Id\" = {reportId} FOR UPDATE").SingleOrDefaultAsync(ct); if (report is null) return NotFound();
        if (report.Status is "RESOLVED" or "DISMISSED") return Conflict("This report is already closed.");
        var previous = report.Status; report.Status = status; report.UpdatedAt = DateTime.UtcNow;
        report.ResolvedAt = status is "RESOLVED" or "DISMISSED" ? report.UpdatedAt : null;
        report.ResolutionDetails = status is "RESOLVED" or "DISMISSED" ? request.ResolutionDetails?.Trim() : null;
        var audit = Audit(report, UserId, "STATUS_CHANGED", previous, status, request.ResolutionDetails);
        db.ModerationActions.Add(audit);
        await db.SaveChangesAsync(ct);
        if (status is "RESOLVED" or "DISMISSED")
            await notifications.QueueAsync(report.ReporterId, UserId, "REPORT_" + status, "Report update",
                status == "RESOLVED" ? "Your report has been reviewed and resolved." : "Your report has been reviewed and closed.",
                null, null, $"moderation-action:{audit.Id}", ct);
        await tx.CommitAsync(ct);
        return Ok();
    }

    [Authorize(Policy = "Moderation"), HttpPost("moderation/reports/{reportId:guid}/notes")]
    public async Task<IActionResult> Note(Guid reportId, ReportNote request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Note) || request.Note.Length > 2000) return BadRequest("Note must be 1 to 2000 characters.");
        var report = await db.Reports.SingleOrDefaultAsync(x => x.Id == reportId, ct); if (report is null) return NotFound();
        db.ModerationActions.Add(Audit(report, UserId, "INTERNAL_NOTE", null, null, request.Note.Trim())); await db.SaveChangesAsync(ct); return NoContent();
    }

    [Authorize(Policy = "Moderation"), HttpPost("moderation/reports/{reportId:guid}/actions")]
    public async Task<IActionResult> Action(Guid reportId, ModerationActionRequest request, CancellationToken ct)
    {
        var action = request.ActionType?.Trim().ToUpperInvariant(); var reason = request.Reason?.Trim();
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 2000 || action is not ("QUARANTINE" or "RESTORE" or "WARN" or "SUSPEND" or "REINSTATE")) return BadRequest("Unsupported action or invalid reason.");
        if (action == "SUSPEND" && (request.DurationHours is null or < 1 or > 720)) return BadRequest("Suspension duration must be between 1 and 720 hours.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var report = await db.Reports.FromSqlInterpolated($"SELECT * FROM \"Reports\" WHERE \"Id\" = {reportId} FOR UPDATE").SingleOrDefaultAsync(ct); if (report is null) return NotFound();
        if (await db.ModerationActions.AnyAsync(x => x.ReportId == reportId && x.ActionType == action, ct)) return Conflict("This action has already been recorded for this report.");
        var now = DateTime.UtcNow;
        Guid? affectedUserId = report.TargetType switch
        {
            "USER" => report.TargetId,
            "POST" => await db.Posts.Where(x => x.Id == report.TargetId).Select(x => (Guid?)x.AuthorId).SingleOrDefaultAsync(ct),
            "COMMENT" => await db.Comments.Where(x => x.Id == report.TargetId).Select(x => (Guid?)x.AuthorId).SingleOrDefaultAsync(ct),
            "ROOM_MESSAGE" => await db.RoomMessages.Where(x => x.Id == report.TargetId).Select(x => (Guid?)x.SenderId).SingleOrDefaultAsync(ct),
            "DIRECT_MESSAGE" => await db.DirectMessages.Where(x => x.Id == report.TargetId).Select(x => (Guid?)x.SenderId).SingleOrDefaultAsync(ct),
            _ => null
        };
        var changed = report.TargetType switch
        {
            "POST" when action == "QUARANTINE" => await db.Posts.Where(x => x.Id == report.TargetId && x.Status == "ACTIVE" && x.DeletedAt == null && x.QuarantinedAt == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.QuarantinedAt, now), ct),
            "POST" when action == "RESTORE" => await db.Posts.Where(x => x.Id == report.TargetId && x.Status == "ACTIVE" && x.DeletedAt == null && x.QuarantinedAt != null).ExecuteUpdateAsync(s => s.SetProperty(x => x.QuarantinedAt, (DateTime?)null), ct),
            "COMMENT" when action == "QUARANTINE" => await db.Comments.Where(x => x.Id == report.TargetId && x.Status == "ACTIVE" && x.DeletedAt == null && x.QuarantinedAt == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.QuarantinedAt, now), ct),
            "COMMENT" when action == "RESTORE" => await db.Comments.Where(x => x.Id == report.TargetId && x.Status == "ACTIVE" && x.DeletedAt == null && x.QuarantinedAt != null).ExecuteUpdateAsync(s => s.SetProperty(x => x.QuarantinedAt, (DateTime?)null), ct),
            "ROOM_MESSAGE" when action == "QUARANTINE" => await db.RoomMessages.Where(x => x.Id == report.TargetId && x.DeletedAt == null && x.QuarantinedAt == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.QuarantinedAt, now), ct),
            "ROOM_MESSAGE" when action == "RESTORE" => await db.RoomMessages.Where(x => x.Id == report.TargetId && x.DeletedAt == null && x.QuarantinedAt != null).ExecuteUpdateAsync(s => s.SetProperty(x => x.QuarantinedAt, (DateTime?)null), ct),
            "USER" when action == "SUSPEND" => await db.Users.Where(x => x.Id == report.TargetId && x.IsActive && (x.SuspendedUntil == null || x.SuspendedUntil <= now)).ExecuteUpdateAsync(s => s.SetProperty(x => x.SuspendedUntil, (DateTime?)now.AddHours(request.DurationHours!.Value)), ct),
            "USER" when action == "REINSTATE" => await db.Users.Where(x => x.Id == report.TargetId && x.SuspendedUntil > now).ExecuteUpdateAsync(s => s.SetProperty(x => x.SuspendedUntil, (DateTime?)null), ct),
            "USER" when action == "WARN" => await db.Users.Where(x => x.Id == report.TargetId && x.IsActive).ExecuteUpdateAsync(s => s.SetProperty(x => x.UpdatedAt, now), ct),
            "POST" when action is "WARN" or "SUSPEND" => await SuspendOrWarnAuthor(affectedUserId, action, request.DurationHours, now, ct),
            "COMMENT" when action is "WARN" or "SUSPEND" => await SuspendOrWarnAuthor(affectedUserId, action, request.DurationHours, now, ct),
            "ROOM_MESSAGE" when action is "WARN" or "SUSPEND" => await SuspendOrWarnAuthor(affectedUserId, action, request.DurationHours, now, ct),
            "DIRECT_MESSAGE" when action is "WARN" or "SUSPEND" => await SuspendOrWarnAuthor(affectedUserId, action, request.DurationHours, now, ct),
            _ => 0
        };
        if (changed == 0) return BadRequest("Action is unsupported for this target or its state has changed.");
        var state = action switch { "QUARANTINE" => "QUARANTINED", "RESTORE" => "RESTORED", "SUSPEND" => "SUSPENDED", "REINSTATE" => "REINSTATED", _ => "WARNED" };
        var audit = Audit(report, UserId, action, null, state, reason);
        db.ModerationActions.Add(audit);
        await db.SaveChangesAsync(ct);
        if (affectedUserId is Guid recipient)
            await notifications.QueueAsync(recipient, UserId, "MODERATION_" + action, "Account moderation",
                action switch { "SUSPEND" => "Your account has been temporarily suspended.", "REINSTATE" => "Your account has been reinstated.", "WARN" => "You have received a moderation warning.", "QUARANTINE" => "Content associated with your account was hidden for review.", _ => "Content associated with your account was restored." },
                null, null, $"moderation-action:{audit.Id}", ct);
        await tx.CommitAsync(ct);
        if (action == "SUSPEND" && affectedUserId is Guid suspendedUser) await realtime.RevokeUserAsync(suspendedUser, ct);
        return Ok();
    }

    [Authorize(Policy = "Moderation"), HttpGet("moderation/audit")]
    public async Task<IActionResult> AuditHistory([FromQuery] Guid? reportId, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default)
    {
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 100);
        var q = db.ModerationActions.AsNoTracking(); if (reportId.HasValue) q = q.Where(x => x.ReportId == reportId);
        var rows = await q.OrderByDescending(x => x.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new { x.Id, x.ReportId, x.ModeratorId, x.ActionType, x.Note, x.PreviousState, x.NewState, x.CreatedAt }).ToListAsync(ct);
        return Ok(rows);
    }

    private async Task<bool> TargetExists(string type, Guid id, CancellationToken ct)
    {
        if (type == "USER") return id != UserId && await db.Users.AnyAsync(x => x.Id == id && x.IsActive, ct);
        if (type == "POST")
        {
            var postId = await db.Posts.Where(x => x.Id == id && x.Status == "ACTIVE" && x.DeletedAt == null && x.AuthorId != UserId).Select(x => (Guid?)x.Id).SingleOrDefaultAsync(ct);
            return postId.HasValue && await CanViewPost(postId.Value, ct);
        }
        if (type == "COMMENT")
        {
            var postId = await db.Comments.Where(x => x.Id == id && x.AuthorId != UserId && x.Status == "ACTIVE" && x.DeletedAt == null && x.Post.Status == "ACTIVE" && x.Post.DeletedAt == null).Select(x => (Guid?)x.PostId).SingleOrDefaultAsync(ct);
            return postId.HasValue && await CanViewPost(postId.Value, ct);
        }
        if (type == "ROOM_MESSAGE") return await db.RoomMessages.AnyAsync(x => x.Id == id && x.SenderId != UserId && x.DeletedAt == null
            && (x.Room.Community.OwnerId == UserId || db.CommunityMembers.Any(m => m.CommunityId == x.Room.CommunityId && m.UserId == UserId && m.Status == "ACTIVE"))
            && (x.Room.IsPublic || db.RoomMembers.Any(m => m.RoomId == x.RoomId && m.UserId == UserId)), ct);
        if (type == "DIRECT_MESSAGE") return await db.DirectMessages.AnyAsync(x => x.Id == id && x.DeletedAt == null
            && x.SenderId != UserId && db.ConversationMembers.Any(m => m.ConversationId == x.ConversationId && m.UserId == UserId), ct);
        return false;
    }

    private async Task<bool> CanViewPost(Guid postId, CancellationToken ct)
    {
        try { await postAccess.EnsureCanViewAsync(postId, UserId, ct); return true; }
        catch (NotFoundException) { return false; }
    }

    private async Task<int> SuspendOrWarnAuthor(Guid? authorId, string action, int? durationHours, DateTime now, CancellationToken ct)
    {
        if (authorId is not Guid userId) return 0;
        if (action == "WARN") return await db.Users.Where(x => x.Id == userId && x.IsActive)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.UpdatedAt, now), ct);
        if (durationHours is null or < 1 or > 720) return 0;
        return await db.Users.Where(x => x.Id == userId && x.IsActive && (x.SuspendedUntil == null || x.SuspendedUntil <= now))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.SuspendedUntil, (DateTime?)now.AddHours(durationHours.Value)), ct);
    }

    private static ModerationAction Audit(Report report, Guid actor, string action, string? previous, string? next, string? note = null) => new()
    { ReportId = report.Id, ModeratorId = actor, ActionType = action, PreviousState = previous, NewState = next, Note = note, CreatedAt = DateTime.UtcNow };
}

