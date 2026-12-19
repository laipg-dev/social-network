using Microsoft.EntityFrameworkCore;
using SocialNetwork.Application.Common.Exceptions;
using SocialNetwork.Application.Content.Communities.Authorization;
using SocialNetwork.Application.Content.Communities.Interfaces;
using SocialNetwork.Application.Content.Communities.Models;
using SocialNetwork.Domain.Communities.Enums;
using SocialNetwork.Infrastructure.Persistence;

namespace SocialNetwork.Infrastructure.Authorization;

public class CommunityAuthorizationService : ICommunityAuthorization
{
    private readonly AppDbContext _dbContext;

    public CommunityAuthorizationService(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<CommunityAccess> GetAccessAsync(
        Guid communityId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var community = await _dbContext.Communities.AsNoTracking()
            .Where(x => x.Id == communityId)
            .Select(x => new CommunityAuthorizationSnapshot(
                x.OwnerId,
                _dbContext.CommunityMembers
                    .Where(member => member.CommunityId == communityId && member.UserId == userId)
                    .Select(member => member.Status)
                    .FirstOrDefault(),
                _dbContext.CommunityBans.Any(ban => ban.CommunityId == communityId && ban.UserId == userId
                    && ban.RevokedAt == null
                    && (ban.ExpiresAt == null || ban.ExpiresAt > DateTime.UtcNow))))
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("Community", communityId);

        var roleRows = await GetRolePermissionRowsAsync(communityId, userId, cancellationToken);
        return BuildCommunityAccess(community, userId, roleRows);
    }

    public async Task<CommunityAccess> RequireCommunityPermissionAsync(
        Guid communityId,
        Guid userId,
        string permission,
        CancellationToken cancellationToken = default)
    {
        var access = await GetAccessAsync(
            communityId,
            userId,
            cancellationToken);

        if (access.IsOwner)
        {
            return access;
        }

        if (!access.IsMember)
        {
            throw new ForbiddenException(
                "You are not a member of this community.");
        }

        if (!HasPermission(access.Permissions, permission))
        {
            throw new ForbiddenException(
                "You do not have permission to perform this action.");
        }

        return access;
    }

    private static bool HasPermission(
        IReadOnlyCollection<string> permissions,
        string requiredPermission)
    {
        if (permissions.Contains(requiredPermission, StringComparer.Ordinal))
        {
            return true;
        }

        return requiredPermission is CommunityPermissions.RoomEdit
                or CommunityPermissions.RoomDelete
            && permissions.Contains(
                CommunityPermissions.RoomManage,
                StringComparer.Ordinal);
    }

    public async Task<RoomAccess> GetRoomAccessAsync(
        Guid roomId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var room = await _dbContext.Rooms.AsNoTracking()
            .Where(x => x.Id == roomId)
            .Select(x => new RoomAuthorizationSnapshot(
                x.CommunityId,
                x.Type,
                x.IsPublic,
                x.Community.OwnerId,
                _dbContext.CommunityMembers
                    .Where(member => member.CommunityId == x.CommunityId && member.UserId == userId)
                    .Select(member => member.Status)
                    .FirstOrDefault(),
                _dbContext.CommunityBans.Any(ban => ban.CommunityId == x.CommunityId && ban.UserId == userId
                    && ban.RevokedAt == null
                    && (ban.ExpiresAt == null || ban.ExpiresAt > DateTime.UtcNow)),
                _dbContext.RoomMembers.Any(member => member.RoomId == roomId && member.UserId == userId)))
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("Room", roomId);

        var isOwner = room.OwnerId == userId && !room.IsBanned;
        var isActiveMember = !room.IsBanned && room.MembershipStatus == CommunityMemberStatus.Active;
        var roleRows = isOwner || !isActiveMember
            ? []
            : await GetRolePermissionRowsAsync(room.CommunityId, userId, cancellationToken);
        var access = BuildCommunityAccess(room.ToCommunitySnapshot(), userId, roleRows);
        var roleIds = roleRows.Select(x => x.RoleId).Distinct().ToArray();

        var overrides = isOwner || roleIds.Length == 0
            ? []
            : await GetRoomOverridesAsync(roomId, roleIds, cancellationToken);

        return BuildRoomAccess(
            access,
            room.Type,
            room.IsPublic,
            room.IsRoomMember,
            overrides);
    }

    public async Task<bool> CanViewRoomAsync(
        Guid roomId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var room = await _dbContext.Rooms.AsNoTracking()
            .Where(x => x.Id == roomId)
            .Select(x => new RoomVisibilitySnapshot(
                x.IsPublic,
                x.Community.OwnerId,
                _dbContext.CommunityMembers
                    .Where(member => member.CommunityId == x.CommunityId && member.UserId == userId)
                    .Select(member => member.Status)
                    .FirstOrDefault(),
                _dbContext.CommunityBans.Any(ban => ban.CommunityId == x.CommunityId && ban.UserId == userId
                    && ban.RevokedAt == null
                    && (ban.ExpiresAt == null || ban.ExpiresAt > DateTime.UtcNow)),
                _dbContext.RoomMembers.Any(member => member.RoomId == roomId && member.UserId == userId)))
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("Room", roomId);

        if (room.IsBanned)
        {
            return false;
        }

        if (room.OwnerId == userId)
        {
            return true;
        }

        return room.MembershipStatus == CommunityMemberStatus.Active
            && (room.IsPublic || room.IsRoomMember);
    }

    public async Task<IReadOnlyDictionary<Guid, RoomAccess>> GetRoomAccessesAsync(
        Guid communityId,
        Guid userId,
        IReadOnlyCollection<Guid> roomIds,
        CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<Guid, RoomAccess>();

        if (roomIds.Count == 0)
        {
            return result;
        }

        var access = await GetAccessAsync(
            communityId,
            userId,
            cancellationToken);

        var rooms = await _dbContext.Rooms
            .AsNoTracking()
            .Where(x => x.CommunityId == communityId
                && roomIds.Contains(x.Id))
            .Select(x => new { x.Id, x.IsPublic, x.Type })
            .ToListAsync(cancellationToken);

        var joinedRoomIds = await _dbContext.RoomMembers
            .AsNoTracking()
            .Where(x => x.UserId == userId
                && roomIds.Contains(x.RoomId))
            .Select(x => x.RoomId)
            .ToListAsync(cancellationToken);

        var roleIds = access.Roles
            .Select(x => x.Id)
            .ToArray();

        List<OverrideRow> overrideRows = [];

        if (roleIds.Length > 0)
        {
            overrideRows = await _dbContext.RoomRolePermissions
                .AsNoTracking()
                .Where(x => roomIds.Contains(x.RoomId)
                    && roleIds.Contains(x.RoleId))
                .Select(x => new OverrideRow
                {
                    RoomId = x.RoomId,
                    Code = x.Permission.Code,
                    IsAllowed = x.IsAllowed
                })
                .ToListAsync(cancellationToken);
        }

        foreach (var room in rooms)
        {
            var overrides = overrideRows
                .Where(x => x.RoomId == room.Id)
                .Select(x => new RoomPermissionOverride(
                    x.Code,
                    x.IsAllowed))
                .ToArray();

            result[room.Id] = BuildRoomAccess(
                access,
                room.Type,
                room.IsPublic,
                joinedRoomIds.Contains(room.Id),
                overrides);
        }

        return result;
    }

    public async Task<RoomAccess> RequireRoomPermissionAsync(
        Guid roomId,
        Guid userId,
        string permission,
        CancellationToken cancellationToken = default)
    {
        var access = await GetRoomAccessAsync(
            roomId,
            userId,
            cancellationToken);

        if (!access.CanView)
        {
            throw new NotFoundException("Room", roomId);
        }

        if (!HasPermission(access.Permissions, permission))
        {
            throw new ForbiddenException(
                "You do not have permission to perform this action.");
        }

        return access;
    }

    private async Task<IReadOnlyList<RoomPermissionOverride>> GetRoomOverridesAsync(
        Guid roomId,
        IReadOnlyCollection<Guid> roleIds,
        CancellationToken cancellationToken)
    {
        if (roleIds.Count == 0)
        {
            return [];
        }

        var rows = await _dbContext.RoomRolePermissions
            .AsNoTracking()
            .Where(x => x.RoomId == roomId
                && roleIds.Contains(x.RoleId))
            .Select(x => new { x.Permission.Code, x.IsAllowed })
            .ToListAsync(cancellationToken);

        return rows
            .Select(x => new RoomPermissionOverride(
                x.Code,
                x.IsAllowed))
            .ToArray();
    }

    private static RoomAccess BuildRoomAccess(
        CommunityAccess communityAccess,
        string roomType,
        bool isPublic,
        bool isRoomMember,
        IReadOnlyList<RoomPermissionOverride> overrides)
    {
        // Người không phải thành viên Active của Community
        // không được truy cập Room.
        if (!communityAccess.IsMember)
        {
            return new RoomAccess
            {
                CanView = false,
                IsRoomMember = false,
                RoomType = roomType,
                IsPublic = isPublic
            };
        }

        // Community Owner có toàn quyền.
        if (communityAccess.IsOwner)
        {
            return new RoomAccess
            {
                CanView = true,
                IsRoomMember = !isPublic && isRoomMember,
                RoomType = roomType,
                IsPublic = isPublic,
                Permissions = CommunityPermissions.All
            };
        }

        // RoomMember chỉ có ý nghĩa đối với Private Room.
        // Các RoomMember row cũ của Public Room không còn
        // được xem là access grant.
        var hasPrivateAccessGrant = !isPublic && isRoomMember;

        // Lấy quyền từ Role của thành viên Community.
        var permissions = new HashSet<string>(
            communityAccess.Permissions,
            StringComparer.Ordinal);

        // Announcement rooms require an explicit room-level grant to publish.
        // The community role's default MESSAGE_SEND permission still applies
        // unchanged to regular text rooms.
        if (roomType == RoomType.Announcement)
        {
            permissions.Remove(CommunityPermissions.MessageSend);
        }

        // Chỉ áp dụng Override cho quyền hoạt động trong Room.
        // Deny luôn ưu tiên hơn Allow.
        foreach (var group in overrides
            .Where(x => RoomPermissions.Overridable.Contains(x.Code))
            .GroupBy(x => x.Code, StringComparer.Ordinal))
        {
            if (group.Any(x => !x.IsAllowed))
            {
                permissions.Remove(group.Key);
            }
            else
            {
                permissions.Add(group.Key);
            }
        }

        // Public Room:
        // Mọi thành viên Active của Community được truy cập.
        //
        // Private Room visibility is independent of permission to manage it.
        var canView = isPublic || hasPrivateAccessGrant;

        return new RoomAccess
        {
            CanView = canView,
            IsRoomMember = hasPrivateAccessGrant,
            RoomType = roomType,
            IsPublic = isPublic,
            Permissions = permissions.ToArray()
        };
    }

    private async Task<List<RolePermissionRow>> GetRolePermissionRowsAsync(
        Guid communityId,
        Guid userId,
        CancellationToken cancellationToken) =>
        await (
            from memberRole in _dbContext.CommunityMemberRoles.AsNoTracking()
            where memberRole.CommunityId == communityId && memberRole.UserId == userId
            join rolePermission in _dbContext.RolePermissions.AsNoTracking()
                on memberRole.RoleId equals rolePermission.RoleId into permissionRows
            from rolePermission in permissionRows.DefaultIfEmpty()
            select new RolePermissionRow(
                memberRole.RoleId,
                memberRole.Role.Name,
                rolePermission == null ? null : rolePermission.Permission.Code))
        .ToListAsync(cancellationToken);

    private static CommunityAccess BuildCommunityAccess(
        CommunityAuthorizationSnapshot community,
        Guid userId,
        IReadOnlyCollection<RolePermissionRow> roleRows)
    {
        var roles = roleRows
            .GroupBy(x => x.RoleId)
            .Select(group => new CommunityRoleSummary { Id = group.Key, Name = group.First().RoleName })
            .ToArray();
        var isOwner = community.OwnerId == userId && !community.IsBanned;
        var isActiveMember = !community.IsBanned && community.MembershipStatus == CommunityMemberStatus.Active;
        var hasMembership = !community.IsBanned
            && community.MembershipStatus is CommunityMemberStatus.Active or CommunityMemberStatus.Pending;

        if (isOwner)
        {
            return new CommunityAccess
            {
                IsOwner = true,
                HasMembership = true,
                IsMember = true,
                MembershipStatus = community.MembershipStatus ?? CommunityMemberStatus.Active,
                Roles = roles,
                Permissions = CommunityPermissions.All
            };
        }

        if (!isActiveMember)
        {
            return new CommunityAccess
            {
                IsOwner = false,
                IsBanned = community.IsBanned,
                HasMembership = hasMembership,
                IsMember = false,
                MembershipStatus = community.MembershipStatus,
                Roles = hasMembership ? roles : []
            };
        }

        var permissions = new HashSet<string>(StringComparer.Ordinal);
        foreach (var code in roleRows.Select(x => x.PermissionCode).Where(x => x is not null).Distinct(StringComparer.Ordinal))
        {
            switch (code)
            {
                case CommunityPermissions.RoomAccessManage:
                    permissions.Add(CommunityPermissions.RoomMemberManage);
                    break;
                case CommunityPermissions.RoomEdit:
                    permissions.Add(CommunityPermissions.RoomEdit);
                    break;
                case CommunityPermissions.RoomDelete:
                    permissions.Add(CommunityPermissions.RoomDelete);
                    break;
                case CommunityPermissions.RoomManage:
                    permissions.Add(CommunityPermissions.RoomManage);
                    break;
                case CommunityPermissions.CommunityDelete:
                    break;
                default:
                    permissions.Add(code!);
                    break;
            }
        }

        return new CommunityAccess
        {
            IsOwner = false,
            IsBanned = false,
            HasMembership = true,
            IsMember = true,
            MembershipStatus = community.MembershipStatus,
            Roles = roles,
            Permissions = permissions.ToArray()
        };
    }

    private sealed record CommunityAuthorizationSnapshot(
        Guid OwnerId,
        string? MembershipStatus,
        bool IsBanned);

    private sealed record RoomAuthorizationSnapshot(
        Guid CommunityId,
        string Type,
        bool IsPublic,
        Guid OwnerId,
        string? MembershipStatus,
        bool IsBanned,
        bool IsRoomMember)
    {
        public CommunityAuthorizationSnapshot ToCommunitySnapshot() =>
            new(OwnerId, MembershipStatus, IsBanned);
    }

    private sealed record RoomVisibilitySnapshot(
        bool IsPublic,
        Guid OwnerId,
        string? MembershipStatus,
        bool IsBanned,
        bool IsRoomMember);

    private sealed record RolePermissionRow(
        Guid RoleId,
        string RoleName,
        string? PermissionCode);

    private sealed class OverrideRow
    {
        public Guid RoomId { get; init; }

        public string Code { get; init; } = string.Empty;

        public bool IsAllowed { get; init; }
    }
}
