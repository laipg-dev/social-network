using SocialNetwork.Application.Common.Exceptions;
using SocialNetwork.Application.Content.Communities.Authorization;
using SocialNetwork.Application.Content.Communities.Interfaces;
using SocialNetwork.Application.Content.Communities.Requests;
using SocialNetwork.Application.Content.Communities.Responses;
using SocialNetwork.Domain.Communities.Entities;
using SocialNetwork.Domain.Communities.Enums;

namespace SocialNetwork.Application.Content.Communities.Services;

public class CommunityRoleService : ICommunityRoleService
{
    private readonly ICommunityRepository _communityRepository;
    private readonly ICommunityRoleRepository _roleRepository;
    private readonly ICommunityMemberRepository _memberRepository;
    private readonly IPermissionCatalogRepository _permissionRepository;
    private readonly ICommunityAuthorization _authorization;

    public CommunityRoleService(
        ICommunityRepository communityRepository,
        ICommunityRoleRepository roleRepository,
        ICommunityMemberRepository memberRepository,
        IPermissionCatalogRepository permissionRepository,
        ICommunityAuthorization authorization)
    {
        _communityRepository = communityRepository;
        _roleRepository = roleRepository;
        _memberRepository = memberRepository;
        _permissionRepository = permissionRepository;
        _authorization = authorization;
    }

    public async Task<IReadOnlyList<CommunityRoleResponse>> GetRolesAsync(
        Guid currentUserId,
        Guid communityId,
        CancellationToken cancellationToken = default)
    {
        await _authorization.RequireCommunityPermissionAsync(
            communityId,
            currentUserId,
            CommunityPermissions.CommunityRoleView,
            cancellationToken);

        var roles = await _roleRepository.GetByCommunityAsync(
            communityId,
            cancellationToken);

        var counts = await _roleRepository.GetMemberCountsAsync(
            communityId,
            cancellationToken);

        return roles
            .OrderBy(x => x.Name, StringComparer.Ordinal)
            .Select(role => ToResponse(
                role,
                counts.TryGetValue(role.Id, out var count) ? count : 0))
            .ToArray();
    }

    public async Task<CommunityRoleResponse> GetRoleAsync(
        Guid currentUserId,
        Guid communityId,
        Guid roleId,
        CancellationToken cancellationToken = default)
    {
        await _authorization.RequireCommunityPermissionAsync(
            communityId,
            currentUserId,
            CommunityPermissions.CommunityRoleView,
            cancellationToken);

        var role = await GetRoleAsync(
            communityId,
            roleId,
            cancellationToken);

        var counts = await _roleRepository.GetMemberCountsAsync(
            communityId,
            cancellationToken);

        return ToResponse(
            role,
            counts.TryGetValue(role.Id, out var count) ? count : 0);
    }

    public async Task<CommunityRoleResponse> CreateAsync(
        Guid currentUserId,
        Guid communityId,
        CreateCommunityRoleRequest request,
        CancellationToken cancellationToken = default)
    {
        var access = await _authorization.RequireCommunityPermissionAsync(
            communityId,
            currentUserId,
            CommunityPermissions.CommunityRoleManage,
            cancellationToken);

        var name = NormalizeName(request.Name);
        var permissions = await ResolvePermissionSelectionAsync(
            request.PermissionCodes ?? [],
            access,
            cancellationToken);

        if (await _roleRepository.NameExistsAsync(
                communityId,
                name,
                cancellationToken: cancellationToken))
        {
            throw new ConflictException(
                $"Role '{name}' already exists in this community.");
        }

        var roleId = Guid.NewGuid();
        var role = new CommunityRole
        {
            Id = roleId,
            CommunityId = communityId,
            Name = name,
            IsDefault = false,
            Permissions = permissions
                .Select(permission => new RolePermission
                {
                    RoleId = roleId,
                    PermissionId = permission.Id
                })
                .ToList()
        };

        await _roleRepository.AddAsync(role, cancellationToken);

        return ToResponse(role, memberCount: 0, permissions);
    }

    public async Task<CommunityRoleResponse> UpdateAsync(
        Guid currentUserId,
        Guid communityId,
        Guid roleId,
        UpdateCommunityRoleRequest request,
        CancellationToken cancellationToken = default)
    {
        var access = await _authorization.RequireCommunityPermissionAsync(
            communityId,
            currentUserId,
            CommunityPermissions.CommunityRoleManage,
            cancellationToken);

        var role = await GetRoleAsync(
            communityId,
            roleId,
            cancellationToken);

        EnsureNotOwnerRole(role);

        var name = NormalizeName(request.Name);

        if (await _roleRepository.NameExistsAsync(
                communityId,
                name,
                role.Id,
                cancellationToken))
        {
            throw new ConflictException(
                $"Role '{name}' already exists in this community.");
        }

        var permissions = request.PermissionCodes is null
            ? null
            : await ResolvePermissionSelectionAsync(
                request.PermissionCodes,
                access,
                cancellationToken,
                role.Permissions
                    .Where(x => x.Permission is not null)
                    .Select(x => x.Permission.Code)
                    .ToArray());

        role.Name = name;

        if (permissions is null)
        {
            await _roleRepository.UpdateAsync(role, cancellationToken);
        }
        else
        {
            await _roleRepository.UpdateWithPermissionsAsync(
                role,
                permissions.Select(x => x.Id).ToArray(),
                currentUserId,
                cancellationToken);
        }

        var counts = await _roleRepository.GetMemberCountsAsync(
            communityId,
            cancellationToken);

        return ToResponse(
            role,
            counts.TryGetValue(role.Id, out var count) ? count : 0,
            permissions);
    }

    public async Task DeleteAsync(
        Guid currentUserId,
        Guid communityId,
        Guid roleId,
        Guid? reassignToRoleId,
        CancellationToken cancellationToken = default)
    {
        await _authorization.RequireCommunityPermissionAsync(
            communityId,
            currentUserId,
            CommunityPermissions.CommunityRoleManage,
            cancellationToken);

        var role = await GetRoleAsync(
            communityId,
            roleId,
            cancellationToken);

        EnsureNotOwnerRole(role);

        if (role.IsDefault)
        {
            throw new BusinessRuleException(
                "The default role cannot be deleted.");
        }

        var counts = await _roleRepository.GetMemberCountsAsync(
            communityId,
            cancellationToken);

        var memberCount = counts.TryGetValue(role.Id, out var count)
            ? count
            : 0;

        if (memberCount > 0)
        {
            if (!reassignToRoleId.HasValue)
            {
                throw new ConflictException(
                    $"Role '{role.Name}' has {memberCount} member(s). Provide reassignToRoleId to move them.");
            }

            if (reassignToRoleId.Value == role.Id)
            {
                throw new ValidationException(
                    new Dictionary<string, string[]>
                    {
                        ["reassignToRoleId"] =
                            ["A role cannot be reassigned to itself."]
                    });
            }

            var targetRole = await GetRoleAsync(
                communityId,
                reassignToRoleId.Value,
                cancellationToken);

            if (string.Equals(
                    targetRole.Name,
                    CommunityRoleDefaults.Owner,
                    StringComparison.Ordinal))
            {
                throw new BusinessRuleException(
                    "Members cannot be reassigned to the Owner role.");
            }

        }

        await _roleRepository.DeleteWithReassignmentAsync(
            communityId, role.Id, reassignToRoleId, currentUserId, cancellationToken);
    }

    public async Task<CommunityRoleResponse> SetDefaultAsync(
        Guid currentUserId,
        Guid communityId,
        Guid roleId,
        CancellationToken cancellationToken = default)
    {
        await _authorization.RequireCommunityPermissionAsync(
            communityId,
            currentUserId,
            CommunityPermissions.CommunityRoleManage,
            cancellationToken);

        var role = await GetRoleAsync(
            communityId,
            roleId,
            cancellationToken);

        EnsureNotOwnerRole(role);
        // Always serialize the request; the role may have stopped being default while this snapshot waited.
        await _roleRepository.SetDefaultAsync(role, currentUserId, cancellationToken);

        var counts = await _roleRepository.GetMemberCountsAsync(
            communityId,
            cancellationToken);

        return ToResponse(
            role,
            counts.TryGetValue(role.Id, out var count) ? count : 0);
    }

    public async Task<IReadOnlyList<PermissionResponse>> GetPermissionsAsync(
        Guid currentUserId,
        Guid communityId,
        Guid roleId,
        CancellationToken cancellationToken = default)
    {
        await _authorization.RequireCommunityPermissionAsync(
            communityId,
            currentUserId,
            CommunityPermissions.CommunityRoleView,
            cancellationToken);

        var role = await GetRoleAsync(
            communityId,
            roleId,
            cancellationToken);

        return MapPermissions(role);
    }

    public async Task<CommunityRoleResponse> ReplacePermissionsAsync(
        Guid currentUserId,
        Guid communityId,
        Guid roleId,
        UpdateRolePermissionsRequest request,
        CancellationToken cancellationToken = default)
    {
        var access = await _authorization.RequireCommunityPermissionAsync(
            communityId,
            currentUserId,
            CommunityPermissions.CommunityRoleManage,
            cancellationToken);

        var role = await GetRoleAsync(
            communityId,
            roleId,
            cancellationToken);

        EnsureNotOwnerRole(role);

        var permissions = await ResolvePermissionSelectionAsync(
            request.Codes,
            access,
            cancellationToken,
            role.Permissions
                .Where(x => x.Permission is not null)
                .Select(x => x.Permission.Code)
                .ToArray());

        await _roleRepository.ReplacePermissionsAsync(
            role,
            permissions.Select(x => x.Id).ToArray(),
            currentUserId,
            cancellationToken);

        var counts = await _roleRepository.GetMemberCountsAsync(
            communityId,
            cancellationToken);

        return new CommunityRoleResponse
        {
            Id = role.Id,
            Name = role.Name,
            IsDefault = role.IsDefault,
            MemberCount = counts.TryGetValue(role.Id, out var count)
                ? count
                : 0,
            Permissions = MapPermissions(permissions)
        };
    }

    public async Task<CommunityMemberResponse> AssignMemberRolesAsync(
        Guid currentUserId,
        Guid communityId,
        Guid userId,
        UpdateMemberRolesRequest request,
        CancellationToken cancellationToken = default)
    {
        await _authorization.RequireCommunityPermissionAsync(
            communityId,
            currentUserId,
            CommunityPermissions.CommunityRoleManage,
            cancellationToken);

        var community = await _communityRepository.GetByIdAsync(
            communityId,
            cancellationToken)
            ?? throw new NotFoundException("Community", communityId);

        if (community.OwnerId == userId)
        {
            throw new BusinessRuleException(
                "The owner's roles cannot be modified. Transfer ownership instead.");
        }

        var member = await _memberRepository.GetAsync(
            communityId,
            userId,
            includeRoles: false,
            cancellationToken)
            ?? throw new NotFoundException("Membership", userId);

        if (member.Status != CommunityMemberStatus.Active)
        {
            throw new BusinessRuleException(
                "Only active members can be assigned roles.");
        }

        var roles = await _roleRepository.GetByCommunityAsync(
            communityId,
            cancellationToken);

        var rolesById = roles.ToDictionary(x => x.Id);

        var requestedRoleIds = request.RoleIds
            .Distinct()
            .ToArray();

        foreach (var roleId in requestedRoleIds)
        {
            if (!rolesById.TryGetValue(roleId, out var role))
            {
                throw new ValidationException(
                    new Dictionary<string, string[]>
                    {
                        ["RoleIds"] = [$"Role '{roleId}' does not belong to this community."]
                    });
            }

            if (string.Equals(
                    role.Name,
                    CommunityRoleDefaults.Owner,
                    StringComparison.Ordinal))
            {
                throw new BusinessRuleException(
                    "The Owner role cannot be assigned. Transfer ownership instead.");
            }

        }

        Guid[] finalRoleIds;

        if (requestedRoleIds.Length > 0)
        {
            finalRoleIds = requestedRoleIds;
        }
        else
        {
            var defaultRole = roles.FirstOrDefault(x => x.IsDefault)
                ?? throw new BusinessRuleException(
                    "This community has no default role.");

            finalRoleIds = [defaultRole.Id];
        }

        await _memberRepository.AssignRolesAsync(
            communityId, userId, finalRoleIds, currentUserId, cancellationToken);

        var updated = await _memberRepository.GetAsync(
            communityId,
            userId,
            includeRoles: true,
            cancellationToken)
            ?? throw new NotFoundException("Membership", userId);

        return CommunityMemberMapper.ToResponse(updated);
    }

    private async Task<CommunityRole> GetRoleAsync(
        Guid communityId,
        Guid roleId,
        CancellationToken cancellationToken)
    {
        return await _roleRepository.GetAsync(
            communityId,
            roleId,
            includePermissions: true,
            cancellationToken)
            ?? throw new NotFoundException("Role", roleId);
    }

    private static void EnsureNotOwnerRole(CommunityRole role)
    {
        if (string.Equals(
                role.Name,
                CommunityRoleDefaults.Owner,
                StringComparison.Ordinal))
        {
            throw new BusinessRuleException(
                "The Owner role cannot be modified or deleted.");
        }
    }

    private static string NormalizeName(string? name)
    {
        var normalized = name?.Trim();

        if (string.IsNullOrWhiteSpace(normalized))
        {
            throw new ValidationException(
                new Dictionary<string, string[]>
                {
                    [nameof(CreateCommunityRoleRequest.Name)] =
                        ["Name is required."]
                });
        }

        return normalized;
    }

    private static CommunityRoleResponse ToResponse(
        CommunityRole role,
        int memberCount,
        IReadOnlyList<Permission>? permissionOverride = null)
    {
        return new CommunityRoleResponse
        {
            Id = role.Id,
            Name = role.Name,
            IsDefault = role.IsDefault,
            MemberCount = memberCount,
            Permissions = permissionOverride is null
                ? MapPermissions(role)
                : MapPermissions(permissionOverride)
        };
    }

    private static IReadOnlyList<PermissionResponse> MapPermissions(
        CommunityRole role)
    {
        return MapPermissions(role.Permissions
            .Where(x => x.Permission is not null)
            .Select(x => x.Permission));
    }

    private static IReadOnlyList<PermissionResponse> MapPermissions(
        IEnumerable<Permission> permissions)
    {
        var sourcePermissions = permissions.ToArray();
        return sourcePermissions
            .GroupBy(
                permission => CommunityPermissionRules.ToRoleDisplayPermissionCode(permission.Code),
                StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group =>
            {
                var permission = group.FirstOrDefault(item =>
                    string.Equals(item.Code, group.Key, StringComparison.Ordinal))
                    ?? group.First();
                var description = group.Key switch
                {
                    CommunityPermissions.RoomMemberManage
                        when group.Any(item => item.Code == CommunityPermissions.RoomAccessManage)
                        => "Manage room members and private-room access (legacy access-management grant).",
                    CommunityPermissions.RoomManage
                        when !group.Any(item => item.Code == CommunityPermissions.RoomManage)
                            && group.Any(item => item.Code == CommunityPermissions.RoomEdit)
                            && group.Any(item => item.Code == CommunityPermissions.RoomDelete)
                        => "Legacy edit and delete grants together provide room management.",
                    CommunityPermissions.RoomManage
                        when !group.Any(item => item.Code == CommunityPermissions.RoomManage)
                            && group.Any(item => item.Code == CommunityPermissions.RoomEdit)
                            && !group.Any(item => item.Code == CommunityPermissions.RoomDelete)
                        => "Legacy grant: edit, configure, and reorder rooms; does not allow deletion.",
                    CommunityPermissions.RoomManage
                        when !group.Any(item => item.Code == CommunityPermissions.RoomManage)
                            && group.Any(item => item.Code == CommunityPermissions.RoomDelete)
                            && !group.Any(item => item.Code == CommunityPermissions.RoomEdit)
                        => "Legacy grant: delete rooms; does not allow editing.",
                    _ => permission.Description
                };
                return MapPermission(permission, group.Key, description);
            })
            .ToArray();
    }

    private async Task<IReadOnlyList<Permission>> ResolvePermissionSelectionAsync(
        IReadOnlyCollection<string> requestedCodes,
        CommunityAccess access,
        CancellationToken cancellationToken,
        IReadOnlyCollection<string>? existingRoleCodes = null)
    {
        var rawCodes = requestedCodes
            .Where(code => !string.IsNullOrWhiteSpace(code))
            .Select(code => code.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var legacyCodes = rawCodes
            .Where(code => code is CommunityPermissions.RoomAccessManage
                or CommunityPermissions.RoomEdit
                or CommunityPermissions.RoomDelete)
            .ToArray();
        if (legacyCodes.Length > 0)
        {
            throw new ValidationException(
                new Dictionary<string, string[]>
                {
                    ["PermissionCodes"] =
                        [$"Legacy permission(s) cannot be assigned to a Community Role: {string.Join(", ", legacyCodes)}."]
                });
        }

        var codes = rawCodes;

        var roleSelectionErrors = CommunityPermissionRules.ValidateRolePermissionCodes(codes);
        if (roleSelectionErrors.Count > 0)
        {
            throw new ValidationException(
                new Dictionary<string, string[]>
                {
                    ["PermissionCodes"] = roleSelectionErrors.ToArray()
                });
        }

        var permissionCodesToResolve = CommunityPermissionRules.PreserveLegacyRoomManagementGrants(
            codes,
            existingRoleCodes);
        var permissions = await _permissionRepository.GetByCodesAsync(
            permissionCodesToResolve,
            cancellationToken);
        var foundCodes = permissions
            .Select(x => x.Code)
            .ToHashSet(StringComparer.Ordinal);
        var unknownCodes = permissionCodesToResolve
            .Where(code => !foundCodes.Contains(code))
            .ToArray();

        if (unknownCodes.Length > 0)
        {
            throw new ValidationException(
                new Dictionary<string, string[]>
                {
                    ["PermissionCodes"] =
                        [$"Unknown permission(s): {string.Join(", ", unknownCodes)}."]
                });
        }

        var selectionErrors = CommunityPermissionRules.ValidateSelection(codes);
        if (selectionErrors.Count > 0)
        {
            throw new ValidationException(
                new Dictionary<string, string[]>
                {
                    ["PermissionCodes"] = selectionErrors.ToArray()
                });
        }

        if (!access.IsOwner)
        {
            var forbiddenCodes = codes
                .Where(code => !access.Permissions.Contains(code))
                .ToArray();

            if (forbiddenCodes.Length > 0)
            {
                throw new ForbiddenException(
                    $"You cannot grant permissions you do not have: {string.Join(", ", forbiddenCodes)}.");
            }
        }

        return permissions;
    }

    private static PermissionResponse MapPermission(
        Permission permission,
        string? codeOverride = null,
        string? descriptionOverride = null)
    {
        var code = codeOverride ?? permission.Code;
        var metadata = CommunityPermissionRules.GetMetadata(code);
        return new PermissionResponse
        {
            Id = permission.Id,
            Code = code,
            Description = descriptionOverride ?? permission.Description,
            Category = metadata.Category,
            RequiredPermissionCodes = metadata.RequiredPermissionCodes,
            ConflictingPermissionCodes = metadata.ConflictingPermissionCodes,
            IncludedPermissionCodes = metadata.IncludedPermissionCodes,
            IncludedByPermissionCodes = metadata.IncludedByPermissionCodes,
            OverlappingPermissionCodes = metadata.OverlappingPermissionCodes,
            IsEnforced = metadata.IsEnforced
        };
    }
}
