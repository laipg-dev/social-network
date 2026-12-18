using Microsoft.EntityFrameworkCore;
using SocialNetwork.Application.Content.Communities;
using SocialNetwork.Application.Content.Communities.Authorization;
using SocialNetwork.Application.Content.Communities.Interfaces;
using SocialNetwork.Domain.Communities.Entities;
using SocialNetwork.Domain.Communities.Enums;

namespace SocialNetwork.Infrastructure.Persistence.Repositories;

public class CommunityRoleRepository : ICommunityRoleRepository
{
    private readonly AppDbContext _dbContext;
    private readonly ICommunityAuthorization _authorization;

    public CommunityRoleRepository(AppDbContext dbContext, ICommunityAuthorization authorization)
    {
        _dbContext = dbContext;
        _authorization = authorization;
    }

    public async Task<IReadOnlyList<CommunityRole>> GetByCommunityAsync(
        Guid communityId,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.CommunityRoles
            .Include(x => x.Permissions)
            .ThenInclude(x => x.Permission)
            .Where(x => x.CommunityId == communityId)
            .ToListAsync(cancellationToken);
    }

    public async Task<CommunityRole?> GetAsync(
        Guid communityId,
        Guid roleId,
        bool includePermissions = true,
        CancellationToken cancellationToken = default)
    {
        IQueryable<CommunityRole> query = _dbContext.CommunityRoles;

        if (includePermissions)
        {
            query = query
                .Include(x => x.Permissions)
                .ThenInclude(x => x.Permission);
        }

        return await query.FirstOrDefaultAsync(
            x => x.CommunityId == communityId
                && x.Id == roleId,
            cancellationToken);
    }

    public async Task<bool> NameExistsAsync(
        Guid communityId,
        string name,
        Guid? excludeRoleId = null,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.CommunityRoles
            .AsNoTracking()
            .Where(x => x.CommunityId == communityId
                && x.Name == name);

        if (excludeRoleId.HasValue)
        {
            query = query.Where(x => x.Id != excludeRoleId.Value);
        }

        return await query.AnyAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, int>> GetMemberCountsAsync(
        Guid communityId,
        CancellationToken cancellationToken = default)
    {
        var counts = await _dbContext.CommunityMemberRoles
            .AsNoTracking()
            .Where(x => x.CommunityId == communityId)
            .GroupBy(x => x.RoleId)
            .Select(group => new
            {
                RoleId = group.Key,
                Count = group.Count()
            })
            .ToListAsync(cancellationToken);

        return counts.ToDictionary(
            x => x.RoleId,
            x => x.Count);
    }

    public async Task AddAsync(
        CommunityRole role,
        CancellationToken cancellationToken = default)
    {
        await _dbContext.CommunityRoles.AddAsync(
            role,
            cancellationToken);

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(
        CommunityRole role,
        CancellationToken cancellationToken = default)
    {
        _dbContext.Entry(role).State = EntityState.Modified;

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateWithPermissionsAsync(
        CommunityRole role,
        IReadOnlyCollection<Guid> permissionIds,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        await CommunityTransactionLock.AcquireAsync(_dbContext, role.CommunityId, cancellationToken);
        await _authorization.RequireCommunityPermissionAsync(role.CommunityId, actorUserId,
            CommunityPermissions.CommunityRoleManage, cancellationToken);

        if (!await _dbContext.CommunityRoles.AnyAsync(
                x => x.Id == role.Id && x.CommunityId == role.CommunityId,
                cancellationToken))
        {
            throw new SocialNetwork.Application.Common.Exceptions.NotFoundException(
                "Community role",
                role.Id);
        }

        foreach (var tracked in _dbContext.ChangeTracker.Entries<RolePermission>()
                     .Where(entry => entry.Entity.RoleId == role.Id).ToArray())
        {
            tracked.State = EntityState.Detached;
        }

        await _dbContext.RolePermissions
            .Where(x => x.RoleId == role.Id)
            .ExecuteDeleteAsync(cancellationToken);

        _dbContext.Entry(role).State = EntityState.Modified;
        _dbContext.RolePermissions.AddRange(permissionIds.Select(permissionId => new RolePermission
        {
            RoleId = role.Id,
            PermissionId = permissionId
        }));

        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task DeleteAsync(
        CommunityRole role,
        CancellationToken cancellationToken = default)
    {
        _dbContext.CommunityRoles.Remove(role);

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task SetDefaultAsync(
        CommunityRole role,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        await CommunityTransactionLock.AcquireAsync(_dbContext, role.CommunityId, cancellationToken);
        await _authorization.RequireCommunityPermissionAsync(role.CommunityId, actorUserId,
            CommunityPermissions.CommunityRoleManage, cancellationToken);
        foreach (var tracked in _dbContext.ChangeTracker.Entries<CommunityRole>()
                     .Where(x => x.Entity.CommunityId == role.CommunityId && x.Entity.Id == role.Id).ToArray())
            tracked.State = EntityState.Detached;
        var currentRole = await _dbContext.CommunityRoles.SingleOrDefaultAsync(
            x => x.CommunityId == role.CommunityId && x.Id == role.Id, cancellationToken)
            ?? throw new SocialNetwork.Application.Common.Exceptions.NotFoundException("Community role", role.Id);
        if (currentRole.Name == CommunityRoleDefaults.Owner)
            throw new SocialNetwork.Application.Common.Exceptions.BusinessRuleException("The Owner role cannot be modified or deleted.");
        var otherDefaults = await _dbContext.CommunityRoles
            .Where(x => x.CommunityId == currentRole.CommunityId
                && x.Id != currentRole.Id
                && x.IsDefault)
            .ToListAsync(cancellationToken);

        foreach (var other in otherDefaults)
        {
            other.IsDefault = false;
        }

        currentRole.IsDefault = true;

        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        role.IsDefault = true;
    }

    public async Task ReplacePermissionsAsync(
        CommunityRole role,
        IReadOnlyCollection<Guid> permissionIds,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        await CommunityTransactionLock.AcquireAsync(_dbContext, role.CommunityId, cancellationToken);
        await _authorization.RequireCommunityPermissionAsync(role.CommunityId, actorUserId,
            CommunityPermissions.CommunityRoleManage, cancellationToken);
        if (!await _dbContext.CommunityRoles.AnyAsync(x => x.Id == role.Id && x.CommunityId == role.CommunityId, cancellationToken))
            throw new SocialNetwork.Application.Common.Exceptions.NotFoundException("Community role", role.Id);

        foreach (var tracked in _dbContext.ChangeTracker.Entries<RolePermission>()
                     .Where(entry => entry.Entity.RoleId == role.Id).ToArray())
            tracked.State = EntityState.Detached;
        await _dbContext.RolePermissions.Where(x => x.RoleId == role.Id).ExecuteDeleteAsync(cancellationToken);
        _dbContext.RolePermissions.AddRange(permissionIds.Select(permissionId => new RolePermission
        {
            RoleId = role.Id,
            PermissionId = permissionId
        }));
        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task ReassignMembersAsync(
        Guid communityId,
        Guid fromRoleId,
        Guid toRoleId,
        CancellationToken cancellationToken = default)
    {
        var links = await _dbContext.CommunityMemberRoles
            .Where(x => x.CommunityId == communityId
                && x.RoleId == fromRoleId)
            .ToListAsync(cancellationToken);

        var targetUserIds = await _dbContext.CommunityMemberRoles
            .AsNoTracking()
            .Where(x => x.CommunityId == communityId
                && x.RoleId == toRoleId)
            .Select(x => x.UserId)
            .ToListAsync(cancellationToken);

        foreach (var link in links)
        {
            _dbContext.CommunityMemberRoles.Remove(link);

            if (!targetUserIds.Contains(link.UserId))
            {
                _dbContext.CommunityMemberRoles.Add(new CommunityMemberRole
                {
                    CommunityId = communityId,
                    UserId = link.UserId,
                    RoleId = toRoleId
                });
            }
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteWithReassignmentAsync(
        Guid communityId,
        Guid roleId,
        Guid? reassignToRoleId,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        await CommunityTransactionLock.AcquireAsync(_dbContext, communityId, cancellationToken);
        await _authorization.RequireCommunityPermissionAsync(communityId, actorUserId,
            CommunityPermissions.CommunityRoleManage, cancellationToken);

        var role = await _dbContext.CommunityRoles.SingleOrDefaultAsync(
            x => x.Id == roleId && x.CommunityId == communityId, cancellationToken)
            ?? throw new SocialNetwork.Application.Common.Exceptions.NotFoundException("Community role", roleId);
        var links = await _dbContext.CommunityMemberRoles
            .Where(x => x.CommunityId == communityId && x.RoleId == roleId)
            .Select(x => new { x.UserId })
            .ToListAsync(cancellationToken);

        if (links.Count > 0 && !reassignToRoleId.HasValue)
            throw new SocialNetwork.Application.Common.Exceptions.ConflictException("Role has members; provide a reassignment role.");
        if (reassignToRoleId.HasValue)
        {
            var targetExists = await _dbContext.CommunityRoles.AnyAsync(
                x => x.Id == reassignToRoleId.Value && x.CommunityId == communityId, cancellationToken);
            if (!targetExists || reassignToRoleId.Value == roleId)
                throw new SocialNetwork.Application.Common.Exceptions.NotFoundException("Reassignment role", reassignToRoleId.Value);

            var targetUsers = (await _dbContext.CommunityMemberRoles
                .Where(x => x.CommunityId == communityId && x.RoleId == reassignToRoleId.Value)
                .Select(x => x.UserId).ToListAsync(cancellationToken)).ToHashSet();
            _dbContext.ChangeTracker.Entries<CommunityMemberRole>()
                .Where(x => x.Entity.CommunityId == communityId && x.Entity.RoleId == roleId)
                .ToList().ForEach(x => x.State = EntityState.Detached);
            await _dbContext.CommunityMemberRoles
                .Where(x => x.CommunityId == communityId && x.RoleId == roleId)
                .ExecuteDeleteAsync(cancellationToken);
            _dbContext.CommunityMemberRoles.AddRange(links
                .Where(x => !targetUsers.Contains(x.UserId))
                .Select(x => new CommunityMemberRole { CommunityId = communityId, UserId = x.UserId, RoleId = reassignToRoleId.Value }));
        }
        _dbContext.CommunityRoles.Remove(role);
        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
