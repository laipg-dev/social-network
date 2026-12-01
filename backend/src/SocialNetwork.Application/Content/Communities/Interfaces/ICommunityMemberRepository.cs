using SocialNetwork.Domain.Communities.Entities;

namespace SocialNetwork.Application.Content.Communities.Interfaces;

public interface ICommunityMemberRepository
{
    Task<CommunityMember?> GetAsync(
        Guid communityId,
        Guid userId,
        bool includeRoles = false,
        CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<CommunityMember> Items, int TotalCount)> GetPagedAsync(
        Guid communityId,
        string? status,
        Guid? roleId,
        string? search,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<CommunityRole?> GetDefaultRoleAsync(
        Guid communityId,
        CancellationToken cancellationToken = default);

    Task AddAsync(
        CommunityMember member,
        Guid actorUserId,
        CancellationToken cancellationToken = default);

    Task UpdateAsync(
        CommunityMember member,
        Guid actorUserId,
        string? requiredPermission,
        CancellationToken cancellationToken = default);

    Task JoinAsync(Guid communityId, Guid userId, CancellationToken cancellationToken = default);

    Task AssignRolesAsync(
        Guid communityId,
        Guid userId,
        IReadOnlyCollection<Guid> roleIds,
        Guid actorUserId,
        CancellationToken cancellationToken = default);

    Task<CommunityMember> ChangeStatusAsync(Guid communityId, Guid userId, string status,
        Guid actorUserId, string? requiredPermission, string? requiredCurrentStatus,
        CancellationToken cancellationToken = default);

    Task RemoveRolesAsync(
        CommunityMember member,
        CancellationToken cancellationToken = default);

    Task RemoveRolesAsync(
        CommunityMember member,
        IReadOnlyCollection<Guid> roleIds,
        CancellationToken cancellationToken = default);
}
