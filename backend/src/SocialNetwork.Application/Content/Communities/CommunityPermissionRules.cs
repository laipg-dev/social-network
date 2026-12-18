using SocialNetwork.Domain.Communities.Enums;

namespace SocialNetwork.Application.Content.Communities;

public sealed record CommunityPermissionMetadata(
    string Category,
    IReadOnlyList<string> RequiredPermissionCodes,
    IReadOnlyList<string> ConflictingPermissionCodes,
    IReadOnlyList<string> IncludedPermissionCodes,
    IReadOnlyList<string> IncludedByPermissionCodes,
    IReadOnlyList<string> OverlappingPermissionCodes,
    bool IsEnforced);

public static class CommunityPermissionRules
{
    private static readonly IReadOnlyDictionary<string, CommunityPermissionMetadata> Metadata =
        new Dictionary<string, CommunityPermissionMetadata>(StringComparer.Ordinal)
        {
            [CommunityPermissions.CommunityEdit] = Create("Community"),
            [CommunityPermissions.CommunityDelete] = Create("Community"),
            [CommunityPermissions.CommunityMemberView] = Create("Community members"),
            [CommunityPermissions.CommunityMemberManage] = Create("Community members"),
            [CommunityPermissions.CommunityRoleView] = Create("Roles"),
            [CommunityPermissions.CommunityRoleManage] = Create("Roles"),
            [CommunityPermissions.RoomCreate] = Create("Rooms"),
            [CommunityPermissions.RoomManage] = Create("Rooms"),
            [CommunityPermissions.RoomMemberView] = Create("Room members"),
            [CommunityPermissions.RoomMemberManage] = Create("Room members"),
            [CommunityPermissions.MessageSend] = Create("Messages"),
            [CommunityPermissions.MessageDeleteOwn] = Create("Messages"),
            [CommunityPermissions.MessageDeleteAny] = Create("Messages"),
            [CommunityPermissions.MessagePin] = Create("Messages"),
            [CommunityPermissions.CallMuteMember] = Create("Voice / calls"),
            [CommunityPermissions.CallRemoveMember] = Create("Voice / calls")
        };

    public static CommunityPermissionMetadata GetMetadata(string code)
    {
        var metadata = Metadata.TryGetValue(code, out var found)
            ? found
            : Create("Other", isEnforced: false);
        var includedBy = Metadata
            .Where(item => item.Value.IncludedPermissionCodes.Contains(
                code,
                StringComparer.Ordinal))
            .Select(item => item.Key)
            .ToArray();

        return metadata with { IncludedByPermissionCodes = includedBy };
    }

    public static IReadOnlyList<string> ValidateRolePermissionCodes(
        IReadOnlyCollection<string> codes)
    {
        var errors = new List<string>();
        foreach (var code in codes.Distinct(StringComparer.Ordinal))
        {
            if (CommunityPermissions.AssignableToCommunityRoles.Contains(code, StringComparer.Ordinal))
            {
                continue;
            }
            errors.Add($"{code} cannot be assigned to a Community Role.");
        }

        return errors.ToArray();
    }

    public static bool CanDeleteMessage(
        IReadOnlyCollection<string> permissionCodes,
        bool isOwnMessage)
    {
        var requiredPermission = isOwnMessage
            ? CommunityPermissions.MessageDeleteOwn
            : CommunityPermissions.MessageDeleteAny;

        return permissionCodes.Contains(requiredPermission, StringComparer.Ordinal);
    }

    public static bool CanManagePrivateRoomAccess(
        IReadOnlyCollection<string> permissionCodes)
    {
        return permissionCodes.Contains(
                CommunityPermissions.RoomAccessManage,
                StringComparer.Ordinal)
            || permissionCodes.Contains(
                CommunityPermissions.RoomMemberManage,
                StringComparer.Ordinal);
    }

    public static string ToRoleDisplayPermissionCode(string code)
    {
        return code switch
        {
            CommunityPermissions.RoomAccessManage => CommunityPermissions.RoomMemberManage,
            CommunityPermissions.RoomEdit
                or CommunityPermissions.RoomDelete
                or CommunityPermissions.RoomManage => CommunityPermissions.RoomManage,
            _ => code
        };
    }

    public static IReadOnlyList<string> PreserveLegacyRoomManagementGrants(
        IReadOnlyCollection<string> requestedCodes,
        IReadOnlyCollection<string>? existingRoleCodes)
    {
        var requested = requestedCodes.ToHashSet(StringComparer.Ordinal);
        var existing = existingRoleCodes?.ToHashSet(StringComparer.Ordinal)
            ?? new HashSet<string>(StringComparer.Ordinal);

        if (!requested.Contains(CommunityPermissions.RoomManage)
            || existing.Contains(CommunityPermissions.RoomManage))
        {
            return requestedCodes.ToArray();
        }

        var legacyCodes = existing
            .Where(code => code is CommunityPermissions.RoomEdit
                or CommunityPermissions.RoomDelete)
            .ToArray();

        return legacyCodes.Length == 0
            ? requestedCodes.ToArray()
            : requested
                .Where(code => code != CommunityPermissions.RoomManage)
                .Concat(legacyCodes)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
    }

    public static IReadOnlyList<string> ValidateSelection(
        IReadOnlyCollection<string> codes)
    {
        var selected = codes.ToHashSet(StringComparer.Ordinal);
        var errors = new List<string>();

        foreach (var code in selected)
        {
            var metadata = GetMetadata(code);
            foreach (var requiredCode in metadata.RequiredPermissionCodes)
            {
                if (!selected.Contains(requiredCode))
                {
                    errors.Add(
                        $"{code} requires {requiredCode}.");
                }
            }

            foreach (var conflictingCode in metadata.ConflictingPermissionCodes)
            {
                if (selected.Contains(conflictingCode))
                {
                    var pair = new[] { code, conflictingCode }
                        .OrderBy(x => x, StringComparer.Ordinal);
                    errors.Add(
                        $"{string.Join(" and ", pair)} cannot be selected together.");
                }
            }
        }

        return errors.Distinct(StringComparer.Ordinal).ToArray();
    }

    private static CommunityPermissionMetadata Create(
        string category,
        IReadOnlyList<string>? includedPermissionCodes = null,
        IReadOnlyList<string>? overlappingPermissionCodes = null,
        bool isEnforced = true)
    {
        return new CommunityPermissionMetadata(
            category,
            [],
            [],
            includedPermissionCodes ?? [],
            [],
            overlappingPermissionCodes ?? [],
            isEnforced);
    }
}
