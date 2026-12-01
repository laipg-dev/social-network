using Microsoft.EntityFrameworkCore;
using SocialNetwork.Application.Content.Communities.Authorization;
using SocialNetwork.Application.Content.Communities.Interfaces;
using SocialNetwork.Domain.Communities.Entities;
using SocialNetwork.Domain.Communities.Enums;

namespace SocialNetwork.Infrastructure.Persistence.Repositories;

public class RoomPermissionRepository : IRoomPermissionRepository
{
    private readonly AppDbContext _dbContext;
    private readonly ICommunityAuthorization _authorization;

    public RoomPermissionRepository(AppDbContext dbContext, ICommunityAuthorization authorization)
    {
        _dbContext = dbContext;
        _authorization = authorization;
    }

    public async Task<IReadOnlyList<RoomRolePermission>> GetByRoomAsync(
        Guid roomId,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.RoomRolePermissions
            .AsNoTracking()
            .Include(x => x.Role)
            .Include(x => x.Permission)
            .Where(x => x.RoomId == roomId)
            .ToListAsync(cancellationToken);
    }

    public async Task ReplaceRoleOverridesAsync(
        Guid roomId,
        Guid roleId,
        IReadOnlyCollection<(Guid PermissionId, bool IsAllowed)> overrides,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        var communityId = await _dbContext.Rooms.Where(x => x.Id == roomId).Select(x => x.CommunityId).SingleAsync(cancellationToken);
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        await CommunityTransactionLock.AcquireAsync(_dbContext, communityId, cancellationToken);
        await _authorization.RequireCommunityPermissionAsync(communityId, actorUserId, CommunityPermissions.RoomManage, cancellationToken);
        var existing = await _dbContext.RoomRolePermissions
            .Where(x => x.RoomId == roomId
                && x.RoleId == roleId)
            .ToListAsync(cancellationToken);

        _dbContext.RoomRolePermissions.RemoveRange(existing);

        foreach (var (permissionId, isAllowed) in overrides)
        {
            _dbContext.RoomRolePermissions.Add(new RoomRolePermission
            {
                RoomId = roomId,
                RoleId = roleId,
                PermissionId = permissionId,
                IsAllowed = isAllowed
            });
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task RemoveOverrideAsync(
        Guid roomId,
        Guid roleId,
        Guid permissionId,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        var communityId = await _dbContext.Rooms.Where(x => x.Id == roomId).Select(x => x.CommunityId).SingleAsync(cancellationToken);
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        await CommunityTransactionLock.AcquireAsync(_dbContext, communityId, cancellationToken);
        await _authorization.RequireCommunityPermissionAsync(communityId, actorUserId, CommunityPermissions.RoomManage, cancellationToken);
        var entity = await _dbContext.RoomRolePermissions
            .FirstOrDefaultAsync(
                x => x.RoomId == roomId
                    && x.RoleId == roleId
                    && x.PermissionId == permissionId,
                cancellationToken);

        if (entity is null)
        {
            await transaction.CommitAsync(cancellationToken);
            return;
        }

        _dbContext.RoomRolePermissions.Remove(entity);

        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
