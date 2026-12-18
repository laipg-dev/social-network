using Microsoft.EntityFrameworkCore;
using SocialNetwork.Application.Common.Exceptions;
using SocialNetwork.Application.Common.Realtime;
using SocialNetwork.Application.Content.Communities;
using SocialNetwork.Domain.Communities.Enums;
using SocialNetwork.Application.Content.Communities.Interfaces;
using SocialNetwork.Domain.Communities.Entities;

namespace SocialNetwork.Infrastructure.Persistence.Repositories;

public class RoomMemberRepository : IRoomMemberRepository
{
    private readonly AppDbContext _dbContext;

    private readonly IRealtimeEventPublisher _realtime;
    private readonly ICommunityAuthorization _authorization;

    public RoomMemberRepository(AppDbContext dbContext, IRealtimeEventPublisher realtime, ICommunityAuthorization authorization)
    {
        _dbContext = dbContext;
        _realtime = realtime;
        _authorization = authorization;
    }

    public async Task<RoomMember?> GetAsync(
        Guid roomId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.RoomMembers
            .Include(x => x.User)
            .ThenInclude(x => x.Profile)
            .FirstOrDefaultAsync(
                x => x.RoomId == roomId
                    && x.UserId == userId,
                cancellationToken);
    }

    public async Task<IReadOnlyList<RoomMember>> GetByRoomAsync(
        Guid roomId,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.RoomMembers
            .AsNoTracking()
            .Include(x => x.User)
            .ThenInclude(x => x.Profile)
            .Where(x => x.RoomId == roomId)
            .OrderBy(x => x.JoinedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task AddAsync(
        RoomMember member,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        var communityId = await _dbContext.Rooms.Where(x => x.Id == member.RoomId).Select(x => x.CommunityId).SingleAsync(cancellationToken);
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        await CommunityTransactionLock.AcquireAsync(_dbContext, communityId, cancellationToken);
        await RequireAccessManagementPermissionAsync(communityId, actorUserId, cancellationToken);
        var room = await _dbContext.Rooms.SingleAsync(x => x.Id == member.RoomId && x.CommunityId == communityId, cancellationToken);
        if (room.IsPublic)
            throw new BusinessRuleException("Public rooms do not require access grants.");
        var activeMember = await _dbContext.CommunityMembers.AnyAsync(x => x.CommunityId == communityId
            && x.UserId == member.UserId && x.Status == CommunityMemberStatus.Active
            && !_dbContext.CommunityBans.Any(b => b.CommunityId == communityId && b.UserId == member.UserId
                && b.RevokedAt == null && (b.ExpiresAt == null || b.ExpiresAt > DateTime.UtcNow)), cancellationToken);
        if (!activeMember)
            throw new ForbiddenException("Room access grants require an active, non-banned community member.");
        await _dbContext.RoomMembers.AddAsync(
            member,
            cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        await _realtime.EnqueueDurableAsync(MemberEvent("RoomMemberAdded", communityId, member.RoomId, member.UserId,
            await AuthorizedRoomRecipientsAsync(member.RoomId, communityId, cancellationToken)), cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task RemoveAsync(
        RoomMember member,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        var communityId = await _dbContext.Rooms.Where(x => x.Id == member.RoomId).Select(x => x.CommunityId).SingleAsync(cancellationToken);
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        await CommunityTransactionLock.AcquireAsync(_dbContext, communityId, cancellationToken);
        await RequireAccessManagementPermissionAsync(communityId, actorUserId, cancellationToken);
        var recipients = (await AuthorizedRoomRecipientsAsync(member.RoomId, communityId, cancellationToken)).Where(x => x != member.UserId).ToArray();
        _dbContext.RoomMembers.Remove(member);
        await _dbContext.SaveChangesAsync(cancellationToken);
        await _realtime.EnqueueDurableAsync(MemberEvent("RoomMemberRemoved", communityId, member.RoomId, member.UserId, recipients), cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<IReadOnlyCollection<Guid>> AuthorizedRoomRecipientsAsync(Guid roomId, Guid communityId, CancellationToken ct)
    {
        var room = await _dbContext.Rooms.Where(x => x.Id == roomId).Select(x => new { x.IsPublic }).SingleAsync(ct);
        var members = _dbContext.CommunityMembers.Where(x => x.CommunityId == communityId && x.Status == CommunityMemberStatus.Active
            && !_dbContext.CommunityBans.Any(b => b.CommunityId == communityId && b.UserId == x.UserId && b.RevokedAt == null && (b.ExpiresAt == null || b.ExpiresAt > DateTime.UtcNow)));
        if (!room.IsPublic) members = members.Where(x => _dbContext.RoomMembers.Any(m => m.RoomId == roomId && m.UserId == x.UserId)
            || _dbContext.Communities.Any(c => c.Id == communityId && c.OwnerId == x.UserId));
        var result = await members.Select(x => x.UserId).ToListAsync(ct);
        var owner = await _dbContext.Communities.Where(x => x.Id == communityId).Select(x => x.OwnerId).SingleOrDefaultAsync(ct);
        if (owner != Guid.Empty && !await _dbContext.CommunityBans.AnyAsync(x => x.CommunityId == communityId && x.UserId == owner && x.RevokedAt == null && (x.ExpiresAt == null || x.ExpiresAt > DateTime.UtcNow), ct)) result.Add(owner);
        return result.Distinct().ToArray();
    }

    private async Task RequireAccessManagementPermissionAsync(
        Guid communityId,
        Guid actorUserId,
        CancellationToken cancellationToken)
    {
        var access = await _authorization.GetAccessAsync(
            communityId,
            actorUserId,
            cancellationToken);

        if (!access.IsMember
            || (!access.IsOwner
                && !CommunityPermissionRules.CanManagePrivateRoomAccess(
                    access.Permissions)))
        {
            throw new ForbiddenException(
                "You do not have permission to manage private room access.");
        }
    }

    private static RealtimeDelivery MemberEvent(string type, Guid communityId, Guid roomId, Guid userId, IReadOnlyCollection<Guid> recipients) =>
        new(new RealtimeEvent(Guid.NewGuid(), type, 1, DateTime.UtcNow, null, "COMMUNITY", communityId.ToString(),
            new Dictionary<string, object?> { ["roomId"] = roomId, ["userId"] = userId }), recipients, true);
}
