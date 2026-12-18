using SocialNetwork.Application.Content.Communities.Interfaces;
using SocialNetwork.Application.Content.Communities.Responses;
using SocialNetwork.Application.Content.Communities;
using SocialNetwork.Domain.Communities.Enums;

namespace SocialNetwork.Application.Content.Communities.Services;

public class PermissionCatalogService : IPermissionCatalogService
{
    private readonly IPermissionCatalogRepository _permissionRepository;

    public PermissionCatalogService(
        IPermissionCatalogRepository permissionRepository)
    {
        _permissionRepository = permissionRepository;
    }

    public async Task<IReadOnlyList<PermissionResponse>> GetAllAsync(
        CancellationToken cancellationToken = default)
    {
        var permissions = await _permissionRepository.GetAllAsync(
            cancellationToken);

        return permissions
            .Where(x => CommunityPermissions.AssignableToCommunityRoles.Contains(
                x.Code,
                StringComparer.Ordinal))
            .OrderBy(x => x.Code, StringComparer.Ordinal)
            .Select(x =>
            {
                var metadata = CommunityPermissionRules.GetMetadata(x.Code);
                return new PermissionResponse
                {
                    Id = x.Id,
                    Code = x.Code,
                    Description = x.Description,
                    Category = metadata.Category,
                    RequiredPermissionCodes = metadata.RequiredPermissionCodes,
                    ConflictingPermissionCodes = metadata.ConflictingPermissionCodes,
                    IncludedPermissionCodes = metadata.IncludedPermissionCodes,
                    IncludedByPermissionCodes = metadata.IncludedByPermissionCodes,
                    OverlappingPermissionCodes = metadata.OverlappingPermissionCodes,
                    IsEnforced = metadata.IsEnforced
                };
            })
            .ToArray();
    }
}
