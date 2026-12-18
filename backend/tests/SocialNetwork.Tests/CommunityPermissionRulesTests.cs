using SocialNetwork.Application.Content.Communities;
using SocialNetwork.Domain.Communities.Enums;
using Xunit;

namespace SocialNetwork.Tests;

public sealed class CommunityPermissionRulesTests
{
    [Fact]
    public void EverySystemPermissionHasACategoryAndNoUnverifiedRelations()
    {
        foreach (var code in CommunityPermissions.All)
        {
            var metadata = CommunityPermissionRules.GetMetadata(code);

            Assert.NotEqual("Other", metadata.Category);
            Assert.Empty(metadata.RequiredPermissionCodes);
            Assert.Empty(metadata.ConflictingPermissionCodes);
            Assert.True(metadata.IsEnforced);
        }
    }

    [Fact]
    public void CommunityRoleCatalogContainsExactlyTheAssignablePermissions()
    {
        Assert.Equal(15, CommunityPermissions.AssignableToCommunityRoles.Count);
        Assert.DoesNotContain(
            CommunityPermissions.CommunityDelete,
            CommunityPermissions.AssignableToCommunityRoles);
        Assert.Contains(
            CommunityPermissions.RoomManage,
            CommunityPermissions.AssignableToCommunityRoles);
        Assert.DoesNotContain(
            CommunityPermissions.RoomEdit,
            CommunityPermissions.AssignableToCommunityRoles);
        Assert.DoesNotContain(
            CommunityPermissions.RoomDelete,
            CommunityPermissions.AssignableToCommunityRoles);
        Assert.DoesNotContain(
            CommunityPermissions.RoomAccessManage,
            CommunityPermissions.AssignableToCommunityRoles);
        Assert.Empty(CommunityPermissionRules.ValidateSelection(
            CommunityPermissions.AssignableToCommunityRoles));
    }

    [Fact]
    public void OwnerOnlyAndLegacyPermissionsCannotBeAssignedToCustomRoles()
    {
        Assert.NotEmpty(CommunityPermissionRules.ValidateRolePermissionCodes(
            [CommunityPermissions.CommunityDelete]));
        Assert.NotEmpty(CommunityPermissionRules.ValidateRolePermissionCodes(
            [CommunityPermissions.RoomEdit]));
        Assert.NotEmpty(CommunityPermissionRules.ValidateRolePermissionCodes(
            [CommunityPermissions.RoomDelete]));
        Assert.NotEmpty(CommunityPermissionRules.ValidateRolePermissionCodes(
            [CommunityPermissions.RoomAccessManage]));
        Assert.Empty(CommunityPermissionRules.ValidateRolePermissionCodes(
            [CommunityPermissions.RoomManage]));
    }

    [Theory]
    [InlineData(CommunityPermissions.RoomEdit)]
    [InlineData(CommunityPermissions.RoomDelete)]
    public void RoundTrippingLegacyRoomGrantDoesNotUpgradeItToRoomManage(string legacyCode)
    {
        var persistedCodes = CommunityPermissionRules.PreserveLegacyRoomManagementGrants(
            [CommunityPermissions.RoomManage],
            [legacyCode]);

        Assert.Equal([legacyCode], persistedCodes);
    }

    [Fact]
    public void NewRoomManagementGrantRemainsRoomManage()
    {
        Assert.Equal(
            [CommunityPermissions.RoomManage],
            CommunityPermissionRules.PreserveLegacyRoomManagementGrants(
                [CommunityPermissions.RoomManage],
                existingRoleCodes: null));

        Assert.Equal(
            [CommunityPermissions.RoomManage],
            CommunityPermissionRules.PreserveLegacyRoomManagementGrants(
                [CommunityPermissions.RoomManage],
                [CommunityPermissions.RoomManage]));
    }

    [Fact]
    public void RoundTrippingBothLegacyRoomGrantsPreservesBothInsteadOfReplacingThem()
    {
        var persistedCodes = CommunityPermissionRules.PreserveLegacyRoomManagementGrants(
            [CommunityPermissions.RoomManage],
            [CommunityPermissions.RoomEdit, CommunityPermissions.RoomDelete]);

        Assert.Equal(
            new[] { CommunityPermissions.RoomEdit, CommunityPermissions.RoomDelete }
                .OrderBy(code => code, StringComparer.Ordinal),
            persistedCodes.OrderBy(code => code, StringComparer.Ordinal));
    }

    [Fact]
    public void RoomEditAndDeleteAndMessageDeletePermissionsAreIndependent()
    {
        Assert.Empty(CommunityPermissionRules.GetMetadata(
            CommunityPermissions.RoomEdit).IncludedPermissionCodes);
        Assert.Empty(CommunityPermissionRules.GetMetadata(
            CommunityPermissions.RoomDelete).IncludedByPermissionCodes);
        Assert.True(CommunityPermissionRules.CanDeleteMessage(
            [CommunityPermissions.MessageDeleteOwn],
            isOwnMessage: true));
        Assert.False(CommunityPermissionRules.CanDeleteMessage(
            [CommunityPermissions.MessageDeleteOwn],
            isOwnMessage: false));
        Assert.True(CommunityPermissionRules.CanDeleteMessage(
            [CommunityPermissions.MessageDeleteAny],
            isOwnMessage: false));
        Assert.False(CommunityPermissionRules.CanDeleteMessage(
            [CommunityPermissions.MessageDeleteAny],
            isOwnMessage: true));
        Assert.False(CommunityPermissionRules.CanManagePrivateRoomAccess(
            [CommunityPermissions.RoomMemberView]));
        Assert.True(CommunityPermissionRules.CanManagePrivateRoomAccess(
            [CommunityPermissions.RoomMemberManage]));
        Assert.True(CommunityPermissionRules.CanManagePrivateRoomAccess(
            [CommunityPermissions.RoomAccessManage]));
    }
}
