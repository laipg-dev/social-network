using Microsoft.EntityFrameworkCore;
using SocialNetwork.Application.Common.Exceptions;
using SocialNetwork.Application.Common.Realtime;
using SocialNetwork.Application.Content.Communities.Interfaces;
using SocialNetwork.Domain.Communities.Entities;
using SocialNetwork.Domain.Communities.Enums;

namespace SocialNetwork.Infrastructure.Persistence.Repositories;

public class RoomRepository : IRoomRepository
{
    private readonly AppDbContext _dbContext;

    private readonly IRealtimeEventPublisher _realtime;
    private readonly ICommunityAuthorization _authorization;

    public RoomRepository(AppDbContext dbContext, IRealtimeEventPublisher realtime, ICommunityAuthorization authorization)
    {
        _dbContext = dbContext;
        _realtime = realtime;
        _authorization = authorization;
    }

    public async Task<Room?> GetAsync(
        Guid communityId,
        Guid roomId,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.Rooms.FirstOrDefaultAsync(
            x => x.CommunityId == communityId
                && x.Id == roomId,
            cancellationToken);
    }

    public async Task<IReadOnlyList<Room>> GetByCommunityAsync(
        Guid communityId,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.Rooms
            .Where(x => x.CommunityId == communityId)
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> NameExistsAsync(
        Guid communityId,
        string name,
        Guid? excludeRoomId = null,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.Rooms
            .AsNoTracking()
            .Where(x => x.CommunityId == communityId
                && x.Name == name);

        if (excludeRoomId.HasValue)
        {
            query = query.Where(x => x.Id != excludeRoomId.Value);
        }

        return await query.AnyAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, int>> GetMemberCountsAsync(
        Guid communityId,
        CancellationToken cancellationToken = default)
    {
        var counts = await _dbContext.RoomMembers
            .AsNoTracking()
            .Where(x => x.Room.CommunityId == communityId)
            .GroupBy(x => x.RoomId)
            .Select(group => new
            {
                RoomId = group.Key,
                Count = group.Count()
            })
            .ToListAsync(cancellationToken);

        return counts.ToDictionary(
            x => x.RoomId,
            x => x.Count);
    }

    public async Task<int> GetMemberCountAsync(
        Guid roomId,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.RoomMembers
            .AsNoTracking()
            .CountAsync(
                x => x.RoomId == roomId,
                cancellationToken);
    }

    public async Task AddAsync(
        Room room,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        await CommunityTransactionLock.AcquireAsync(_dbContext, room.CommunityId, cancellationToken);
        await _authorization.RequireCommunityPermissionAsync(room.CommunityId, actorUserId, CommunityPermissions.RoomCreate, cancellationToken);
        if (!await _dbContext.Communities.AnyAsync(x => x.Id == room.CommunityId
            && x.Status == SocialNetwork.Domain.Communities.Enums.CommunityStatus.Active, cancellationToken))
            throw new SocialNetwork.Application.Common.Exceptions.BusinessRuleException("Closed communities cannot create rooms.");
        await _dbContext.Rooms.AddAsync(room, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        await _realtime.EnqueueDurableAsync(Event("RoomCreated", room, new Dictionary<string, object?> { ["roomId"] = room.Id, ["isPublic"] = room.IsPublic }, await RecipientsAsync(room, cancellationToken)), cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task UpdateAsync(
        Room room,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        var entry = _dbContext.Entry(room);
        // Keep only fields intentionally changed by the caller. The Room may have been
        // loaded before another Community-serialized mutation acquired this lock.
        var requestedChanges = entry.Properties
            .Where(property => !Equals(property.CurrentValue, property.OriginalValue))
            .ToDictionary(property => property.Metadata.Name, property => property.CurrentValue);
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        await CommunityTransactionLock.AcquireAsync(_dbContext, room.CommunityId, cancellationToken);
        await _authorization.RequireCommunityPermissionAsync(room.CommunityId, actorUserId, CommunityPermissions.RoomManage, cancellationToken);
        // Re-read and rebase the tracked entity after the lock. This preserves unrelated
        // fields written by an earlier operation while applying the caller's changed fields.
        var persisted = await _dbContext.Rooms.AsNoTracking()
            .SingleAsync(x => x.Id == room.Id && x.CommunityId == room.CommunityId, cancellationToken);
        var oldStatus = persisted.Status;
        var oldVisibility = persisted.IsPublic;
        entry.OriginalValues.SetValues(persisted);
        entry.CurrentValues.SetValues(persisted);
        foreach (var (propertyName, value) in requestedChanges)
            entry.Property(propertyName).CurrentValue = value;
        await _dbContext.SaveChangesAsync(cancellationToken);
        var eventType = oldVisibility != room.IsPublic ? "RoomAccessChanged" : oldStatus != room.Status ? "RoomStatusChanged" : "RoomUpdated";
        var recipients = await RecipientsAsync(room, cancellationToken);
        await _realtime.EnqueueDurableAsync(Event(eventType, room, new Dictionary<string, object?> { ["roomId"] = room.Id, ["isPublic"] = room.IsPublic, ["status"] = room.Status }, recipients), cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task SaveChangesAsync(
        CancellationToken cancellationToken = default)
    {
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(
        Room room,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        await CommunityTransactionLock.AcquireAsync(_dbContext, room.CommunityId, cancellationToken);
        var access = await _authorization.GetAccessAsync(room.CommunityId, actorUserId, cancellationToken);
        if (!access.IsMember || (!access.IsOwner && !access.Permissions.Contains(CommunityPermissions.RoomManage)
            && !access.Permissions.Contains(CommunityPermissions.RoomDelete)))
            throw new ForbiddenException("You do not have permission to delete this room.");
        var persisted = await _dbContext.Rooms.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == room.Id && x.CommunityId == room.CommunityId, cancellationToken)
            ?? throw new NotFoundException("Room", room.Id);
        var recipients = await RecipientsAsync(persisted, cancellationToken);
        _dbContext.Entry(room).State = EntityState.Detached;
        _dbContext.Rooms.Remove(persisted);
        await _dbContext.SaveChangesAsync(cancellationToken);
        var evt = new RealtimeEvent(Guid.NewGuid(), "RoomDeleted", 1, DateTime.UtcNow, null, "COMMUNITY", room.CommunityId.ToString(),
            new Dictionary<string, object?> { ["roomId"] = room.Id });
        await _realtime.EnqueueDurableAsync(new(evt, recipients, true), cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<IReadOnlyCollection<Guid>> RecipientsAsync(Room room, CancellationToken ct)
    {
        var members = _dbContext.CommunityMembers.Where(x => x.CommunityId == room.CommunityId && x.Status == SocialNetwork.Domain.Communities.Enums.CommunityMemberStatus.Active
            && !_dbContext.CommunityBans.Any(b => b.CommunityId == room.CommunityId && b.UserId == x.UserId && b.RevokedAt == null && (b.ExpiresAt == null || b.ExpiresAt > DateTime.UtcNow)));
        if (!room.IsPublic) members = members.Where(x => _dbContext.RoomMembers.Any(m => m.RoomId == room.Id && m.UserId == x.UserId)
            || _dbContext.Communities.Any(c => c.Id == room.CommunityId && c.OwnerId == x.UserId)
            || _dbContext.CommunityMemberRoles.Where(r => r.CommunityId == room.CommunityId && r.UserId == x.UserId).SelectMany(r => r.Role.Permissions)
                .Any(p => p.Permission.Code == "ROOM_MANAGE" || p.Permission.Code == "ROOM_MEMBER_MANAGE"));
        var result = await members.Select(x => x.UserId).ToListAsync(ct);
        var owner = await _dbContext.Communities.Where(x => x.Id == room.CommunityId).Select(x => x.OwnerId).SingleOrDefaultAsync(ct);
        if (owner != Guid.Empty && !await _dbContext.CommunityBans.AnyAsync(x => x.CommunityId == room.CommunityId && x.UserId == owner && x.RevokedAt == null && (x.ExpiresAt == null || x.ExpiresAt > DateTime.UtcNow), ct)) result.Add(owner);
        return result.Distinct().ToArray();
    }

    private static RealtimeDelivery Event(string type, Room room, IReadOnlyDictionary<string, object?> payload, IReadOnlyCollection<Guid> recipients) =>
        new(new RealtimeEvent(Guid.NewGuid(), type, 1, DateTime.UtcNow, null, "COMMUNITY", room.CommunityId.ToString(), payload), recipients, true);
}
