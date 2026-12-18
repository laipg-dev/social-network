using SocialNetwork.Application.Content.Communities.Authorization;
using SocialNetwork.Application.Content.Communities.Interfaces;
using SocialNetwork.Application.Content.Communities.Models;
using SocialNetwork.Application.Content.Communities.Requests;
using SocialNetwork.Application.Content.Communities.Services;
using SocialNetwork.Domain.Communities.Entities;
using SocialNetwork.Domain.Communities.Enums;
using SocialNetwork.Domain.Identity.Entities;
using Xunit;

namespace SocialNetwork.Tests;

public sealed class CommunityRolePositionAuthorizationTests
{
    [Fact]
    public async Task RoleManagerCanAssignRoleRegardlessOfStoredPosition()
    {
        var communityId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var memberId = Guid.NewGuid();
        var role = new CommunityRole
        {
            CommunityId = communityId,
            Name = "Legacy high-position role",
            Position = 100
        };
        var community = new Community { Id = communityId, OwnerId = ownerId };
        var memberUser = new User
        {
            Id = memberId,
            Username = "member",
            Email = "member@example.test"
        };
        var member = new CommunityMember
        {
            CommunityId = communityId,
            UserId = memberId,
            User = memberUser,
            Status = CommunityMemberStatus.Active
        };
        var memberRepository = new InMemoryMemberRepository(member, role);
        var access = new CommunityAccess
        {
            IsMember = true,
            HasMembership = true,
            Permissions = [CommunityPermissions.CommunityRoleManage]
        };
        var service = new CommunityRoleService(
            new InMemoryCommunityRepository(community),
            new InMemoryRoleRepository([role]),
            memberRepository,
            new EmptyPermissionCatalogRepository(),
            new InMemoryAuthorization(access));

        var response = await service.AssignMemberRolesAsync(
            actorId,
            communityId,
            memberId,
            new UpdateMemberRolesRequest { RoleIds = [role.Id] });

        Assert.Equal(new[] { role.Id }, memberRepository.AssignedRoleIds);
        Assert.Equal(role.Name, Assert.Single(response.Roles).Name);
    }

    private sealed class InMemoryAuthorization(CommunityAccess access) : ICommunityAuthorization
    {
        public Task<CommunityAccess> RequireCommunityPermissionAsync(
            Guid communityId,
            Guid userId,
            string permission,
            CancellationToken cancellationToken = default)
        {
            Assert.Contains(permission, access.Permissions);
            return Task.FromResult(access);
        }

        public Task<CommunityAccess> GetAccessAsync(
            Guid communityId,
            Guid userId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(access);

        public Task<RoomAccess> GetRoomAccessAsync(
            Guid roomId,
            Guid userId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyDictionary<Guid, RoomAccess>> GetRoomAccessesAsync(
            Guid communityId,
            Guid userId,
            IReadOnlyCollection<Guid> roomIds,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<RoomAccess> RequireRoomPermissionAsync(
            Guid roomId,
            Guid userId,
            string permission,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class InMemoryCommunityRepository(Community community) : ICommunityRepository
    {
        public Task<Community?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult<Community?>(id == community.Id ? community : null);

        public Task<(IReadOnlyList<Community> Items, int TotalCount)> GetPagedAsync(
            Guid currentUserId, string? search, int page, int pageSize, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<string>> GetSlugsWithPrefixAsync(string baseSlug, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> IsMemberAsync(Guid communityId, Guid userId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<int> GetMemberCountAsync(Guid communityId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyDictionary<Guid, int>> GetMemberCountsAsync(
            IReadOnlyCollection<Guid> communityIds, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task AddAsync(Community value, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task UpdateAsync(Community value, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task DeleteAsync(Community value, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class InMemoryRoleRepository(IReadOnlyList<CommunityRole> roles) : ICommunityRoleRepository
    {
        public Task<IReadOnlyList<CommunityRole>> GetByCommunityAsync(Guid communityId, CancellationToken cancellationToken = default) =>
            Task.FromResult(roles);

        public Task<CommunityRole?> GetAsync(
            Guid communityId, Guid roleId, bool includePermissions = true, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> NameExistsAsync(
            Guid communityId, string name, Guid? excludeRoleId = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyDictionary<Guid, int>> GetMemberCountsAsync(Guid communityId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task AddAsync(CommunityRole role, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task UpdateAsync(CommunityRole role, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task UpdateWithPermissionsAsync(
            CommunityRole role, IReadOnlyCollection<Guid> permissionIds, Guid actorUserId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task DeleteAsync(CommunityRole role, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task SetDefaultAsync(CommunityRole role, Guid actorUserId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task ReplacePermissionsAsync(
            CommunityRole role, IReadOnlyCollection<Guid> permissionIds, Guid actorUserId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task ReassignMembersAsync(
            Guid communityId, Guid fromRoleId, Guid toRoleId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task DeleteWithReassignmentAsync(
            Guid communityId, Guid roleId, Guid? reassignToRoleId, Guid actorUserId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class InMemoryMemberRepository(CommunityMember member, CommunityRole role) : ICommunityMemberRepository
    {
        public IReadOnlyCollection<Guid> AssignedRoleIds { get; private set; } = [];

        public Task<CommunityMember?> GetAsync(
            Guid communityId, Guid userId, bool includeRoles = false, CancellationToken cancellationToken = default) =>
            Task.FromResult<CommunityMember?>(communityId == member.CommunityId && userId == member.UserId ? member : null);

        public Task AssignRolesAsync(
            Guid communityId, Guid userId, IReadOnlyCollection<Guid> roleIds, Guid actorUserId, CancellationToken cancellationToken = default)
        {
            AssignedRoleIds = roleIds.ToArray();
            member.Roles = roleIds.Select(roleId => new CommunityMemberRole
            {
                CommunityId = communityId,
                UserId = userId,
                RoleId = roleId,
                Role = role
            }).ToArray();
            return Task.CompletedTask;
        }

        public Task<(IReadOnlyList<CommunityMember> Items, int TotalCount)> GetPagedAsync(
            Guid communityId, string? status, Guid? roleId, string? search, int page, int pageSize, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<CommunityRole?> GetDefaultRoleAsync(Guid communityId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task AddAsync(CommunityMember value, Guid actorUserId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task UpdateAsync(
            CommunityMember value, Guid actorUserId, string? requiredPermission, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task JoinAsync(Guid communityId, Guid userId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<CommunityMember> ChangeStatusAsync(
            Guid communityId, Guid userId, string status, Guid actorUserId, string? requiredPermission,
            string? requiredCurrentStatus, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task RemoveRolesAsync(CommunityMember value, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task RemoveRolesAsync(
            CommunityMember value, IReadOnlyCollection<Guid> roleIds, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class EmptyPermissionCatalogRepository : IPermissionCatalogRepository
    {
        public Task<IReadOnlyList<Permission>> GetAllAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<Permission>> GetByCodesAsync(
            IReadOnlyCollection<string> codes, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyDictionary<string, Guid>> GetIdsByCodesAsync(
            IReadOnlyCollection<string> codes, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
