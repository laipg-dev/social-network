using SocialNetwork.Application.Content.Communities.Interfaces;
using SocialNetwork.Application.Content.Communities.Services;
using SocialNetwork.Domain.Communities.Entities;
using SocialNetwork.Domain.Communities.Enums;
using Xunit;

namespace SocialNetwork.Tests;

public sealed class PermissionCatalogServiceTests
{
    [Fact]
    public async Task CatalogExposesOnlyTheFifteenAssignablePermissions()
    {
        var permissions = CommunityPermissions.All
            .Concat(
            [
                CommunityPermissions.RoomEdit,
                CommunityPermissions.RoomDelete,
                CommunityPermissions.RoomAccessManage
            ])
            .Distinct(StringComparer.Ordinal)
            .Select(code => new Permission { Code = code })
            .ToArray();
        var service = new PermissionCatalogService(
            new InMemoryPermissionCatalogRepository(permissions));

        var catalog = await service.GetAllAsync();

        Assert.Equal(15, catalog.Count);
        Assert.Equal(
            CommunityPermissions.AssignableToCommunityRoles.OrderBy(code => code, StringComparer.Ordinal),
            catalog.Select(permission => permission.Code));
        Assert.DoesNotContain(
            catalog,
            permission => permission.Code == CommunityPermissions.CommunityDelete
                || permission.Code == CommunityPermissions.RoomEdit
                || permission.Code == CommunityPermissions.RoomDelete
                || permission.Code == CommunityPermissions.RoomAccessManage);
    }

    private sealed class InMemoryPermissionCatalogRepository(
        IReadOnlyCollection<Permission> permissions) : IPermissionCatalogRepository
    {
        public Task<IReadOnlyList<Permission>> GetAllAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Permission>>(permissions.ToArray());

        public Task<IReadOnlyList<Permission>> GetByCodesAsync(
            IReadOnlyCollection<string> codes,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Permission>>(
                permissions.Where(permission => codes.Contains(
                    permission.Code,
                    StringComparer.Ordinal)).ToArray());

        public Task<IReadOnlyDictionary<string, Guid>> GetIdsByCodesAsync(
            IReadOnlyCollection<string> codes,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, Guid>>(
                permissions
                    .Where(permission => codes.Contains(permission.Code, StringComparer.Ordinal))
                    .ToDictionary(permission => permission.Code, permission => permission.Id, StringComparer.Ordinal));
    }
}
