using Microsoft.EntityFrameworkCore;
using SocialNetwork.Application.Common.Exceptions;
using SocialNetwork.Application.Content.Communities;
using SocialNetwork.Application.Content.Communities.Authorization;
using SocialNetwork.Application.Content.Communities.Interfaces;
using SocialNetwork.Domain.Communities.Entities;
using SocialNetwork.Domain.Communities.Enums;

namespace SocialNetwork.Infrastructure.Persistence.Repositories;

public class CommunityMemberRepository : ICommunityMemberRepository
{
    private readonly AppDbContext _dbContext;
    private readonly ICommunityAuthorization _authorization;

    public CommunityMemberRepository(AppDbContext dbContext, ICommunityAuthorization authorization)
    {
        _dbContext = dbContext;
        _authorization = authorization;
    }

    public async Task<CommunityMember?> GetAsync(
        Guid communityId,
        Guid userId,
        bool includeRoles = false,
        CancellationToken cancellationToken = default)
    {
        IQueryable<CommunityMember> query = _dbContext.CommunityMembers
            .Include(x => x.User)
            .ThenInclude(x => x.Profile);

        if (includeRoles)
        {
            query = query
                .Include(x => x.Roles)
                .ThenInclude(x => x.Role);
        }

        return await query.FirstOrDefaultAsync(
            x => x.CommunityId == communityId
                && x.UserId == userId,
            cancellationToken);
    }

    public async Task<(IReadOnlyList<CommunityMember> Items, int TotalCount)> GetPagedAsync(
        Guid communityId,
        string? status,
        Guid? roleId,
        string? search,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        IQueryable<CommunityMember> query = _dbContext.CommunityMembers
            .AsNoTracking()
            .Include(x => x.User)
            .ThenInclude(x => x.Profile)
            .Include(x => x.Roles)
            .ThenInclude(x => x.Role)
            .Where(x => x.CommunityId == communityId
                && !_dbContext.CommunityBans.Any(b => b.CommunityId == communityId && b.UserId == x.UserId
                    && b.RevokedAt == null && (b.ExpiresAt == null || b.ExpiresAt > DateTime.UtcNow)));

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(x => x.Status == status);
        }

        if (roleId.HasValue)
        {
            query = query.Where(x =>
                x.Roles.Any(role => role.RoleId == roleId.Value));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = $"%{EscapeLikePattern(search.Trim())}%";

            query = query.Where(x =>
                EF.Functions.ILike(x.User.Username, pattern, "\\")
                || (x.User.Profile != null
                    && x.User.Profile.DisplayName != null
                    && EF.Functions.ILike(
                        x.User.Profile.DisplayName,
                        pattern,
                        "\\")));
        }

        var totalCount = await query.CountAsync(cancellationToken);

        var items = await query
            .OrderByDescending(x => x.RequestedAt)
            .ThenBy(x => x.UserId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public async Task<CommunityRole?> GetDefaultRoleAsync(
        Guid communityId,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.CommunityRoles
            .AsNoTracking()
            .FirstOrDefaultAsync(
                x => x.CommunityId == communityId
                    && x.IsDefault,
                cancellationToken);
    }

    public async Task AddAsync(
        CommunityMember member,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        await CommunityTransactionLock.AcquireAsync(_dbContext, member.CommunityId, cancellationToken);
        if (actorUserId != member.UserId)
            throw new ForbiddenException("Only the joining user can create their membership request.");
        var actorAccess = await _authorization.GetAccessAsync(member.CommunityId, actorUserId, cancellationToken);
        if (actorAccess.IsBanned)
            throw new ForbiddenException("Banned users cannot join or request to join this community.");
        await EnsureNotBannedAsync(member, cancellationToken);
        await _dbContext.CommunityMembers.AddAsync(
            member,
            cancellationToken);

        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task UpdateAsync(
        CommunityMember member,
        Guid actorUserId,
        string? requiredPermission,
        CancellationToken cancellationToken = default)
    {
        _dbContext.ChangeTracker.DetectChanges();
        var staleEntry = _dbContext.Entry(member);
        var originalStatus = staleEntry.State == EntityState.Detached
            ? null
            : staleEntry.Property(x => x.Status).OriginalValue;
        var changedValues = staleEntry.Properties
            .Where(x => x.IsModified && !x.Metadata.IsPrimaryKey())
            .ToDictionary(x => x.Metadata.Name, x => x.CurrentValue);
        var roleAdds = _dbContext.ChangeTracker.Entries<CommunityMemberRole>()
            .Where(x => x.Entity.CommunityId == member.CommunityId && x.Entity.UserId == member.UserId && x.State == EntityState.Added)
            .Select(x => x.Entity.RoleId).Distinct().ToArray();
        var roleRemoves = _dbContext.ChangeTracker.Entries<CommunityMemberRole>()
            .Where(x => x.Entity.CommunityId == member.CommunityId && x.Entity.UserId == member.UserId && x.State == EntityState.Deleted)
            .Select(x => x.Entity.RoleId).Distinct().ToArray();

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        await CommunityTransactionLock.AcquireAsync(_dbContext, member.CommunityId, cancellationToken);
        if (requiredPermission is not null)
            await _authorization.RequireCommunityPermissionAsync(member.CommunityId, actorUserId, requiredPermission, cancellationToken);
        else
        {
            if (actorUserId != member.UserId)
                throw new ForbiddenException("A user without a management permission cannot change another member.");
            var actorAccess = await _authorization.GetAccessAsync(member.CommunityId, actorUserId, cancellationToken);
            if (actorAccess.IsBanned)
                throw new ForbiddenException("Banned users cannot change community membership.");
        }

        DetachMemberSnapshot(member.CommunityId, member.UserId);
        var current = await _dbContext.CommunityMembers.Include(x => x.Roles).ThenInclude(x => x.Role)
            .SingleOrDefaultAsync(x => x.CommunityId == member.CommunityId && x.UserId == member.UserId, cancellationToken)
            ?? throw new SocialNetwork.Application.Common.Exceptions.NotFoundException("Membership", member.UserId);
        if (changedValues.TryGetValue(nameof(CommunityMember.Status), out var requestedStatus)
            && Equals(requestedStatus, CommunityMemberStatus.Active)
            && await _dbContext.CommunityBans.AnyAsync(x => x.CommunityId == member.CommunityId
                && x.UserId == member.UserId && x.RevokedAt == null
                && (x.ExpiresAt == null || x.ExpiresAt > DateTime.UtcNow), cancellationToken))
            throw new ForbiddenException("Banned users cannot join, request to join, or activate membership in this community.");
        if (changedValues.ContainsKey(nameof(CommunityMember.Status))
            && originalStatus is not null && originalStatus != current.Status)
            throw new BusinessRuleException("Membership status changed while this update was waiting for the Community lock.");
        foreach (var (name, value) in changedValues)
        {
            var property = _dbContext.Entry(current).Property(name);
            property.CurrentValue = value;
            property.IsModified = true;
        }
        foreach (var roleId in roleRemoves)
        {
            var existing = current.Roles.FirstOrDefault(x => x.RoleId == roleId);
            if (existing is not null) _dbContext.CommunityMemberRoles.Remove(existing);
        }
        foreach (var roleId in roleAdds)
        {
            if (current.Roles.Any(x => x.RoleId == roleId)) continue;
            if (!await _dbContext.CommunityRoles.AnyAsync(x => x.CommunityId == current.CommunityId && x.Id == roleId, cancellationToken))
                throw new SocialNetwork.Application.Common.Exceptions.NotFoundException("Community role", roleId);
            _dbContext.CommunityMemberRoles.Add(new CommunityMemberRole
            {
                CommunityId = current.CommunityId, UserId = current.UserId, RoleId = roleId
            });
        }
        if (current.Status is CommunityMemberStatus.Left or CommunityMemberStatus.Rejected)
        {
            foreach (var link in _dbContext.ChangeTracker.Entries<CommunityMemberRole>()
                         .Where(x => x.Entity.CommunityId == current.CommunityId && x.Entity.UserId == current.UserId).ToArray())
                link.State = EntityState.Detached;
            current.Roles.Clear();
            await _dbContext.CommunityMemberRoles.Where(x => x.CommunityId == current.CommunityId && x.UserId == current.UserId)
                .ExecuteDeleteAsync(cancellationToken);
        }
        await EnsureNotBannedAsync(current, cancellationToken);

        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task JoinAsync(Guid communityId, Guid userId, CancellationToken cancellationToken = default)
    {
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        await CommunityTransactionLock.AcquireAsync(_dbContext, communityId, cancellationToken);

        var access = await _authorization.GetAccessAsync(communityId, userId, cancellationToken);
        if (access.IsBanned)
            throw new ForbiddenException("Banned users cannot join or request to join this community.");
        var community = await _dbContext.Communities.AsNoTracking().SingleOrDefaultAsync(x => x.Id == communityId, cancellationToken)
            ?? throw new SocialNetwork.Application.Common.Exceptions.NotFoundException("Community", communityId);
        if (community.Status != CommunityStatus.Active)
            throw new BusinessRuleException("This community is closed and does not accept new members.");

        DetachMemberSnapshot(communityId, userId);
        var member = await _dbContext.CommunityMembers.Include(x => x.Roles)
            .SingleOrDefaultAsync(x => x.CommunityId == communityId && x.UserId == userId, cancellationToken);
        if (member?.Status == CommunityMemberStatus.Active)
            throw new SocialNetwork.Application.Common.Exceptions.ConflictException("You are already a member of this community.");
        if (member?.Status == CommunityMemberStatus.Pending)
            throw new SocialNetwork.Application.Common.Exceptions.ConflictException("Your join request is already pending.");

        var now = DateTime.UtcNow;
        var becomesActive = community.IsPublic;
        if (member is null)
        {
            member = new CommunityMember
            {
                CommunityId = communityId, UserId = userId,
                Status = becomesActive ? CommunityMemberStatus.Active : CommunityMemberStatus.Pending,
                RequestedAt = now, JoinedAt = becomesActive ? now : null
            };
            await _dbContext.CommunityMembers.AddAsync(member, cancellationToken);
        }
        else
        {
            member.Status = becomesActive ? CommunityMemberStatus.Active : CommunityMemberStatus.Pending;
            member.RequestedAt = now;
            member.JoinedAt = becomesActive ? now : null;
            member.LeftAt = null;
            member.UpdatedAt = now;
        }

        if (becomesActive && member.Roles.Count == 0)
        {
            var defaultRole = await _dbContext.CommunityRoles.AsNoTracking().SingleOrDefaultAsync(
                x => x.CommunityId == communityId && x.IsDefault, cancellationToken)
                ?? throw new BusinessRuleException("This community has no default role configured.");
            _dbContext.CommunityMemberRoles.Add(new CommunityMemberRole
            {
                CommunityId = communityId, UserId = userId, RoleId = defaultRole.Id
            });
        }
        await EnsureNotBannedAsync(member, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private void DetachMemberSnapshot(Guid communityId, Guid userId)
    {
        foreach (var tracked in _dbContext.ChangeTracker.Entries<CommunityMemberRole>()
                     .Where(x => x.Entity.CommunityId == communityId && x.Entity.UserId == userId).ToArray())
            tracked.State = EntityState.Detached;
        foreach (var tracked in _dbContext.ChangeTracker.Entries<CommunityMember>()
                     .Where(x => x.Entity.CommunityId == communityId && x.Entity.UserId == userId).ToArray())
            tracked.State = EntityState.Detached;
    }

    public async Task<CommunityMember> ChangeStatusAsync(
        Guid communityId, Guid userId, string status, Guid actorUserId,
        string? requiredPermission, string? requiredCurrentStatus,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        await CommunityTransactionLock.AcquireAsync(_dbContext, communityId, cancellationToken);
        if (requiredPermission is not null)
            await _authorization.RequireCommunityPermissionAsync(communityId, actorUserId, requiredPermission, cancellationToken);
        else if (actorUserId != userId)
            throw new ForbiddenException("A user without a management permission cannot change another member.");

        foreach (var tracked in _dbContext.ChangeTracker.Entries<CommunityMemberRole>()
                     .Where(x => x.Entity.CommunityId == communityId && x.Entity.UserId == userId).ToArray())
            tracked.State = EntityState.Detached;
        foreach (var tracked in _dbContext.ChangeTracker.Entries<CommunityMember>()
                     .Where(x => x.Entity.CommunityId == communityId && x.Entity.UserId == userId).ToArray())
            tracked.State = EntityState.Detached;

        var member = await _dbContext.CommunityMembers.Include(x => x.Roles).ThenInclude(x => x.Role)
            .SingleOrDefaultAsync(x => x.CommunityId == communityId && x.UserId == userId, cancellationToken)
            ?? throw new SocialNetwork.Application.Common.Exceptions.NotFoundException("Membership", userId);
        if (requiredCurrentStatus is not null && member.Status != requiredCurrentStatus)
            throw new BusinessRuleException("Only pending join requests can be processed.");
        if (status == CommunityMemberStatus.Left && member.Status is CommunityMemberStatus.Left or CommunityMemberStatus.Rejected)
            throw new BusinessRuleException("This user is not an active member of the community.");

        var now = DateTime.UtcNow;
        member.Status = status;
        member.UpdatedAt = now;
        if (status == CommunityMemberStatus.Active)
        {
            member.JoinedAt ??= now;
            member.LeftAt = null;
            if (member.Roles.Count == 0)
            {
                var role = await _dbContext.CommunityRoles.AsNoTracking().SingleOrDefaultAsync(
                    x => x.CommunityId == communityId && x.IsDefault, cancellationToken)
                    ?? throw new BusinessRuleException("This community has no default role configured.");
                _dbContext.CommunityMemberRoles.Add(new CommunityMemberRole { CommunityId = communityId, UserId = userId, RoleId = role.Id });
            }
        }
        else
        {
            member.LeftAt = now;
        }
        if (status is CommunityMemberStatus.Left or CommunityMemberStatus.Rejected)
        {
            foreach (var link in _dbContext.ChangeTracker.Entries<CommunityMemberRole>()
                         .Where(x => x.Entity.CommunityId == communityId && x.Entity.UserId == userId).ToArray())
                link.State = EntityState.Detached;
            member.Roles.Clear();
            await _dbContext.CommunityMemberRoles.Where(x => x.CommunityId == communityId && x.UserId == userId)
                .ExecuteDeleteAsync(cancellationToken);
        }
        await EnsureNotBannedAsync(member, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return member;
    }

    public async Task AssignRolesAsync(
        Guid communityId,
        Guid userId,
        IReadOnlyCollection<Guid> roleIds,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        await CommunityTransactionLock.AcquireAsync(_dbContext, communityId, cancellationToken);
        var actorAccess = await _authorization.RequireCommunityPermissionAsync(communityId, actorUserId,
            CommunityPermissions.CommunityRoleManage, cancellationToken);

        // The service may have loaded this Membership and its role links before waiting
        // for the Community lock. Detach those snapshots so all state below is from
        // reads made after the lock was acquired.
        foreach (var tracked in _dbContext.ChangeTracker.Entries<CommunityMemberRole>()
                     .Where(x => x.Entity.CommunityId == communityId && x.Entity.UserId == userId).ToArray())
            tracked.State = EntityState.Detached;
        foreach (var tracked in _dbContext.ChangeTracker.Entries<CommunityMember>()
                     .Where(x => x.Entity.CommunityId == communityId && x.Entity.UserId == userId).ToArray())
            tracked.State = EntityState.Detached;

        var member = await _dbContext.CommunityMembers
            .Include(x => x.Roles).ThenInclude(x => x.Role)
            .SingleOrDefaultAsync(
            x => x.CommunityId == communityId && x.UserId == userId, cancellationToken)
            ?? throw new SocialNetwork.Application.Common.Exceptions.NotFoundException("Membership", userId);
        if (member.Status != CommunityMemberStatus.Active)
            throw new BusinessRuleException("Only active members can be assigned roles.");
        if (await _dbContext.CommunityBans.AnyAsync(x => x.CommunityId == communityId && x.UserId == userId
            && x.RevokedAt == null && (x.ExpiresAt == null || x.ExpiresAt > DateTime.UtcNow), cancellationToken))
            throw new ForbiddenException("Banned members cannot be assigned roles.");

        var distinctRoleIds = roleIds.Distinct().ToArray();
        var roles = await _dbContext.CommunityRoles
            .Where(x => x.CommunityId == communityId && distinctRoleIds.Contains(x.Id))
            .ToListAsync(cancellationToken);
        if (roles.Count != distinctRoleIds.Length)
            throw new SocialNetwork.Application.Common.Exceptions.NotFoundException("Community role", distinctRoleIds.First(id => roles.All(r => r.Id != id)));
        if (roles.Any(x => x.Name == CommunityRoleDefaults.Owner))
            throw new BusinessRuleException("The Owner role cannot be assigned. Transfer ownership instead.");
        foreach (var role in roles)
            RolePositionRules.EnsureCanManagePosition(actorAccess, role.Position);
        foreach (var link in member.Roles)
            if (link.Role is not null)
                RolePositionRules.EnsureCanManagePosition(actorAccess, link.Role.Position);

        await _dbContext.CommunityMemberRoles
            .Where(x => x.CommunityId == communityId && x.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);
        _dbContext.CommunityMemberRoles.AddRange(distinctRoleIds.Select(roleId => new CommunityMemberRole
        {
            CommunityId = communityId,
            UserId = userId,
            RoleId = roleId
        }));
        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task EnsureNotBannedAsync(CommunityMember member, CancellationToken ct)
    {
        if (member.Status is CommunityMemberStatus.Left or CommunityMemberStatus.Rejected)
            return;

        var communityIsActive = await _dbContext.Communities.AnyAsync(x => x.Id == member.CommunityId
            && x.Status == CommunityStatus.Active, ct);
        if (!communityIsActive)
            throw new BusinessRuleException("Closed communities do not accept membership changes.");

        var banned = await _dbContext.CommunityBans.AnyAsync(x => x.CommunityId == member.CommunityId
            && x.UserId == member.UserId && x.RevokedAt == null
            && (x.ExpiresAt == null || x.ExpiresAt > DateTime.UtcNow), ct);
        if (banned)
            throw new ForbiddenException("Banned users cannot join, request to join, or activate membership in this community.");
    }

    public Task RemoveRolesAsync(
        CommunityMember member,
        CancellationToken cancellationToken = default)
    {
        _dbContext.CommunityMemberRoles.RemoveRange(member.Roles);

        return Task.CompletedTask;
    }

    public Task RemoveRolesAsync(
        CommunityMember member,
        IReadOnlyCollection<Guid> roleIds,
        CancellationToken cancellationToken = default)
    {
        var links = member.Roles
            .Where(x => roleIds.Contains(x.RoleId))
            .ToArray();

        _dbContext.CommunityMemberRoles.RemoveRange(links);

        return Task.CompletedTask;
    }

    private static string EscapeLikePattern(string value)
    {
        return value
            .Replace("\\", "\\\\")
            .Replace("%", "\\%")
            .Replace("_", "\\_");
    }
}
