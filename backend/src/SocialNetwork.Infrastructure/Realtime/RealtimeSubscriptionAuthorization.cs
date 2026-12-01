using Microsoft.EntityFrameworkCore;
using SocialNetwork.Application.Common.Realtime;
using SocialNetwork.Domain.Communities.Enums;
using SocialNetwork.Infrastructure.Persistence;

namespace SocialNetwork.Infrastructure.Realtime;

public sealed class RealtimeSubscriptionAuthorization(AppDbContext db) : IRealtimeSubscriptionAuthorization
{
    public async Task<bool> CanSubscribeAsync(Guid userId, string resourceType, Guid resourceId, CancellationToken cancellationToken = default)
    {
        var type = resourceType.Trim().ToUpperInvariant();
        if (type == "COMMUNITY")
            return await db.Communities.AsNoTracking().AnyAsync(x => x.Id == resourceId && x.Status == "ACTIVE", cancellationToken)
                && await IsActiveMemberAsync(resourceId, userId, cancellationToken);
        if (type == "ROOM")
        {
            var room = await db.Rooms.AsNoTracking().Where(x => x.Id == resourceId && x.Status == "ACTIVE")
                .Select(x => new { x.CommunityId, x.IsPublic }).SingleOrDefaultAsync(cancellationToken);
            if (room is null || !await IsActiveMemberAsync(room.CommunityId, userId, cancellationToken)) return false;
            if (!await db.Communities.AsNoTracking().AnyAsync(x => x.Id == room.CommunityId && x.Status == "ACTIVE", cancellationToken)) return false;
            if (room.IsPublic) return true;
            var owner = await db.Communities.AsNoTracking().AnyAsync(x => x.Id == room.CommunityId && x.OwnerId == userId, cancellationToken);
            return owner || await db.RoomMembers.AnyAsync(x => x.RoomId == resourceId && x.UserId == userId, cancellationToken)
                || await db.CommunityMemberRoles.Where(x => x.CommunityId == room.CommunityId && x.UserId == userId)
                    .SelectMany(x => x.Role.Permissions).AnyAsync(x => x.Permission.Code == "ROOM_MANAGE" || x.Permission.Code == "ROOM_MEMBER_MANAGE", cancellationToken);
        }
        if (type == "DIRECT_CONVERSATION")
        {
            var conversation = await db.Conversations.AsNoTracking().Where(x => x.Id == resourceId)
                .Select(x => new { x.Type, Members = x.Members.Select(m => m.UserId).ToArray() })
                .SingleOrDefaultAsync(cancellationToken);
            if (conversation is null || !conversation.Members.Contains(userId)) return false;
            if (!await IsAccountUsableAsync(userId, cancellationToken)) return false;
            if (conversation.Type == "DIRECT")
            {
                var other = conversation.Members.SingleOrDefault(x => x != userId);
                if (other == Guid.Empty || !await IsAccountUsableAsync(other, cancellationToken)) return false;
                if (await db.UserBlocks.AnyAsync(x => (x.BlockerId == userId && x.BlockedId == other)
                    || (x.BlockerId == other && x.BlockedId == userId), cancellationToken)) return false;
            }
            return true;
        }
        return false;
    }

    public async Task<IReadOnlyCollection<Guid>> ResolveRecipientsAsync(string resourceType, Guid resourceId, CancellationToken cancellationToken = default)
    {
        var type = resourceType.Trim().ToUpperInvariant();
        if (type == "COMMUNITY")
        {
            var recipients = await db.CommunityMembers.AsNoTracking().Where(x => x.CommunityId == resourceId && x.Status == CommunityMemberStatus.Active
                    && db.Communities.Any(c => c.Id == resourceId && c.Status == "ACTIVE")
                    && !db.CommunityBans.Any(b => b.CommunityId == resourceId && b.UserId == x.UserId && b.RevokedAt == null && (b.ExpiresAt == null || b.ExpiresAt > DateTime.UtcNow)))
                .Select(x => x.UserId).ToArrayAsync(cancellationToken);
            var owner = await db.Communities.AsNoTracking().Where(c => c.Id == resourceId && c.Status == "ACTIVE")
                .Select(c => c.OwnerId).SingleOrDefaultAsync(cancellationToken);
            if (owner == Guid.Empty || await db.CommunityBans.AnyAsync(b => b.CommunityId == resourceId && b.UserId == owner
                && b.RevokedAt == null && (b.ExpiresAt == null || b.ExpiresAt > DateTime.UtcNow), cancellationToken)) return recipients;
            return recipients.Append(owner).Distinct().ToArray();
        }
        if (type == "ROOM")
        {
            var room = await db.Rooms.AsNoTracking().Where(x => x.Id == resourceId && x.Status == "ACTIVE")
                .Select(x => new { x.CommunityId, x.IsPublic }).SingleOrDefaultAsync(cancellationToken);
            if (room is null || !await db.Communities.AsNoTracking().AnyAsync(x => x.Id == room.CommunityId && x.Status == "ACTIVE", cancellationToken)) return [];
            var q = db.CommunityMembers.AsNoTracking().Where(x => x.CommunityId == room.CommunityId && x.Status == CommunityMemberStatus.Active
                && !db.CommunityBans.Any(b => b.CommunityId == room.CommunityId && b.UserId == x.UserId && b.RevokedAt == null && (b.ExpiresAt == null || b.ExpiresAt > DateTime.UtcNow)));
            if (!room.IsPublic) q = q.Where(x => db.RoomMembers.Any(m => m.RoomId == resourceId && m.UserId == x.UserId)
                || db.Communities.Any(c => c.Id == room.CommunityId && c.OwnerId == x.UserId)
                || db.CommunityMemberRoles.Where(r => r.CommunityId == room.CommunityId && r.UserId == x.UserId).SelectMany(r => r.Role.Permissions)
                    .Any(p => p.Permission.Code == "ROOM_MANAGE" || p.Permission.Code == "ROOM_MEMBER_MANAGE"));
            var recipients = await q.Select(x => x.UserId).ToListAsync(cancellationToken);
            var ownerId = await db.Communities.AsNoTracking().Where(c => c.Id == room.CommunityId && c.Status == "ACTIVE")
                .Select(c => c.OwnerId).SingleOrDefaultAsync(cancellationToken);
            if (ownerId != Guid.Empty && !await db.CommunityBans.AnyAsync(b => b.CommunityId == room.CommunityId && b.UserId == ownerId
                && b.RevokedAt == null && (b.ExpiresAt == null || b.ExpiresAt > DateTime.UtcNow), cancellationToken)) recipients.Add(ownerId);
            return recipients.Distinct().ToArray();
        }
        if (type == "DIRECT_CONVERSATION")
            return await db.ConversationMembers.AsNoTracking().Where(x => x.ConversationId == resourceId)
                .Select(x => x.UserId).ToArrayAsync(cancellationToken);
        return [];
    }

    private async Task<bool> IsActiveMemberAsync(Guid communityId, Guid userId, CancellationToken ct)
    {
        var banned = await db.CommunityBans.AnyAsync(x => x.CommunityId == communityId && x.UserId == userId && x.RevokedAt == null && (x.ExpiresAt == null || x.ExpiresAt > DateTime.UtcNow), ct);
        if (banned) return false;
        var owner = await db.Communities.AnyAsync(x => x.Id == communityId && x.OwnerId == userId, ct);
        return owner || await db.CommunityMembers.AnyAsync(x => x.CommunityId == communityId && x.UserId == userId && x.Status == CommunityMemberStatus.Active, ct);
    }

    private Task<bool> IsAccountUsableAsync(Guid userId, CancellationToken ct) =>
        db.Users.AsNoTracking().AnyAsync(x => x.Id == userId && x.IsActive
            && (x.SuspendedUntil == null || x.SuspendedUntil <= DateTime.UtcNow), ct);
}
