using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using System.Reflection;
using System.Text.Json;
using SocialNetwork.Application.Common.Exceptions;
using SocialNetwork.Application.Common.Realtime;
using SocialNetwork.Application.Common.Storage;
using SocialNetwork.Application.Content.Communities.Authorization;
using SocialNetwork.Application.Content.Communities.Interfaces;
using SocialNetwork.Application.Content.Communities.Requests;
using SocialNetwork.Application.Content.Communities.Services;
using SocialNetwork.Application.Content.Messaging.RoomMessages;
using SocialNetwork.Application.Content.Comments.Requests;
using SocialNetwork.Application.Content.Posts.Requests;
using SocialNetwork.Application.Content.Posts.Services;
using SocialNetwork.Application.Content.Reactions.Requests;
using SocialNetwork.Domain.Communities.Entities;
using SocialNetwork.Domain.Communities.Enums;
using SocialNetwork.Domain.Content.Entities;
using SocialNetwork.Domain.Identity.Entities;
using SocialNetwork.Domain.Messaging.Entities;
using SocialNetwork.Domain.Moderation.Entities;
using SocialNetwork.Domain.Notification.Entities;
using SocialNetwork.Infrastructure.Identity;
using SocialNetwork.Infrastructure.Content.Comments;
using SocialNetwork.Infrastructure.Content.Reactions;
using SocialNetwork.Infrastructure.Messaging;
using SocialNetwork.Infrastructure.Persistence;
using SocialNetwork.Infrastructure.Persistence.Repositories;
using SocialNetwork.Infrastructure.Realtime;
using Xunit;

namespace SocialNetwork.Tests;

[CollectionDefinition("G2 PostgreSQL integration", DisableParallelization = true)]
public sealed class G2PostgreSqlIntegrationCollection { }

internal sealed class PostgreSqlFactAttribute : FactAttribute
{
    public PostgreSqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("G2_POSTGRES_TEST_CONNECTION")))
            Skip = "Set G2_POSTGRES_TEST_CONNECTION to the dedicated disposable PostgreSQL database to run this integration test.";
    }
}

internal sealed class PostgreSqlTheoryAttribute : TheoryAttribute
{
    public PostgreSqlTheoryAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("G2_POSTGRES_TEST_CONNECTION")))
            Skip = "Set G2_POSTGRES_TEST_CONNECTION to the dedicated disposable PostgreSQL database to run this integration test.";
    }
}

/// <summary>
/// Opt-in integration coverage. Set G2_POSTGRES_TEST_CONNECTION to a disposable PostgreSQL
/// database (never a developer or shared database); migrations are applied only to that DB.
/// </summary>
[Collection("G2 PostgreSQL integration")]
public sealed class CommunityBanMessageConcurrencyTests
{
    private static readonly string? Connection = Environment.GetEnvironmentVariable("G2_POSTGRES_TEST_CONNECTION");

    [PostgreSqlFact]
    public async Task ApproveAndRejectSerializeAndRejectRechecksPendingAfterLock()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var defaultRole = new CommunityRole { CommunityId = data.Community, Name = "default-member", Position = 0, IsDefault = true };
        await using (var seed = fx.Context("membership-race-seed"))
        {
            seed.CommunityRoles.Add(defaultRole);
            var member = await seed.CommunityMembers.SingleAsync(x => x.CommunityId == data.Community && x.UserId == data.Member);
            member.Status = CommunityMemberStatus.Pending;
            await seed.SaveChangesAsync();
        }

        var gate = new Gate();
        var approveDb = fx.Context("membership-approve-first");
        var approve = new CommunityMemberRepository(approveDb,
            new IntegrationAuthorization(fx.Options("membership-approve-auth"), gate, gateOnFirstPermission: true));
        var approveTask = approve.ChangeStatusAsync(data.Community, data.Member, CommunityMemberStatus.Active,
            data.Owner, CommunityPermissions.CommunityMemberManage, CommunityMemberStatus.Pending);
        await WaitForGateAsync(gate, approveTask);

        var rejectDb = fx.Context("membership-reject-second");
        var reject = new CommunityMemberRepository(rejectDb,
            new IntegrationAuthorization(fx.Options("membership-reject-auth"), null));
        var rejectTask = reject.ChangeStatusAsync(data.Community, data.Member, CommunityMemberStatus.Rejected,
            data.Owner, CommunityPermissions.CommunityMemberManage, CommunityMemberStatus.Pending);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await fx.WaitUntilBlockedAsync(fx.AppName("membership-reject-second"), rejectTask,
            "reject waiting behind approve Community lock", timeout.Token, approveTask, gate);

        gate.Release.TrySetResult();
        await approveTask;
        await Assert.ThrowsAsync<BusinessRuleException>(() => rejectTask);
        await using var check = fx.Context("membership-race-check");
        var final = await check.CommunityMembers.Include(x => x.Roles)
            .SingleAsync(x => x.CommunityId == data.Community && x.UserId == data.Member);
        Assert.Equal(CommunityMemberStatus.Active, final.Status);
        Assert.Single(final.Roles);
        Assert.Equal(defaultRole.Id, final.Roles.Single().RoleId);
        Assert.Equal(final.Roles.Count, final.Roles.Select(x => x.RoleId).Distinct().Count());
    }

    [PostgreSqlTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task JoinAndSetDefaultSerializeInEitherLockOrder(bool setDefaultFirst)
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var oldDefault = new CommunityRole { CommunityId = data.Community, Name = "old-default", Position = 0, IsDefault = true };
        var newDefault = new CommunityRole { CommunityId = data.Community, Name = "new-default", Position = 0 };
        await using (var seed = fx.Context("join-default-seed"))
        {
            seed.CommunityRoles.AddRange(oldDefault, newDefault);
            var member = await seed.CommunityMembers.SingleAsync(x => x.CommunityId == data.Community && x.UserId == data.Member);
            member.Status = CommunityMemberStatus.Left;
            member.LeftAt = DateTime.UtcNow;
            await seed.SaveChangesAsync();
        }

        var gate = new Gate();
        var defaultTask = new CommunityRoleRepository(fx.Context("join-default-operation"),
            new IntegrationAuthorization(fx.Options("join-default-auth"), gate, gateOnFirstPermission: true))
            .SetDefaultAsync(newDefault, data.Owner);
        Task joinTask;
        if (setDefaultFirst)
        {
            await WaitForGateAsync(gate, defaultTask);
            joinTask = new CommunityMemberRepository(fx.Context("join-after-default"),
                new IntegrationAuthorization(fx.Options("join-after-default-auth"), null)).JoinAsync(data.Community, data.Member);
            using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await fx.WaitUntilBlockedAsync(fx.AppName("join-after-default"), joinTask,
                "Join waits behind SetDefault Community lock", wait.Token, defaultTask, gate);
            gate.Release.TrySetResult();
            await defaultTask;
            await joinTask;
        }
        else
        {
            // Pause Join after it has the Community row lock but before it reads the default role.
            gate = new Gate();
            joinTask = new CommunityMemberRepository(fx.Context("join-before-default"),
                new IntegrationAuthorization(fx.Options("join-before-default-auth"), gate, gateOnFirstAccess: true))
                .JoinAsync(data.Community, data.Member);
            await WaitForGateAsync(gate, joinTask);
            defaultTask = new CommunityRoleRepository(fx.Context("default-after-join"),
                new IntegrationAuthorization(fx.Options("default-after-join-auth"), null))
                .SetDefaultAsync(newDefault, data.Owner);
            using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await fx.WaitUntilBlockedAsync(fx.AppName("default-after-join"), defaultTask,
                "SetDefault waits behind Join Community lock", wait.Token, joinTask, gate);
            gate.Release.TrySetResult();
            await joinTask;
            await defaultTask;
        }

        await using var check = fx.Context("join-default-check");
        var actualDefault = await check.CommunityRoles.Where(x => x.CommunityId == data.Community && x.IsDefault)
            .Select(x => x.Id).SingleAsync();
        var roles = await check.CommunityMemberRoles.Where(x => x.CommunityId == data.Community && x.UserId == data.Member)
            .Select(x => x.RoleId).ToArrayAsync();
        Assert.Single(roles);
        Assert.Equal(setDefaultFirst ? newDefault.Id : oldDefault.Id, roles[0]);
        Assert.Equal(newDefault.Id, actualDefault);
        Assert.Equal(roles.Length, roles.Distinct().Count());
    }

    [PostgreSqlTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task JoinAndKickSerializeInEitherLockOrder(bool joinFirst)
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var role = new CommunityRole { CommunityId = data.Community, Name = "join-kick-default", Position = 0, IsDefault = true };
        await using (var seed = fx.Context("join-kick-seed"))
        {
            seed.CommunityRoles.Add(role);
            var seedMember = await seed.CommunityMembers.SingleAsync(x => x.CommunityId == data.Community && x.UserId == data.Member);
            seedMember.Roles.Add(new CommunityMemberRole { CommunityId = data.Community, UserId = data.Member, RoleId = role.Id });
            await seed.SaveChangesAsync();
        }
        var gate = new Gate();
        Task first;
        Task second;
        string firstName;
        string secondName;
        if (joinFirst)
        {
            firstName = "join-kick-join-first"; secondName = "join-kick-kick-second";
            first = new CommunityMemberRepository(fx.Context(firstName),
                new IntegrationAuthorization(fx.Options("join-kick-join-auth"), gate, gateOnFirstAccess: true))
                .JoinAsync(data.Community, data.Member);
            await WaitForGateAsync(gate, first);
            second = new CommunityMemberRepository(fx.Context(secondName),
                new IntegrationAuthorization(fx.Options("join-kick-kick-auth"), null))
                .ChangeStatusAsync(data.Community, data.Member, CommunityMemberStatus.Left, data.Owner,
                    CommunityPermissions.CommunityMemberManage, null);
        }
        else
        {
            firstName = "join-kick-kick-first"; secondName = "join-kick-join-second";
            first = new CommunityMemberRepository(fx.Context(firstName),
                new IntegrationAuthorization(fx.Options("join-kick-kick-first-auth"), gate, gateOnFirstPermission: true))
                .ChangeStatusAsync(data.Community, data.Member, CommunityMemberStatus.Left, data.Owner,
                    CommunityPermissions.CommunityMemberManage, null);
            await WaitForGateAsync(gate, first);
            second = new CommunityMemberRepository(fx.Context(secondName),
                new IntegrationAuthorization(fx.Options("join-kick-join-auth"), null)).JoinAsync(data.Community, data.Member);
        }
        using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await fx.WaitUntilBlockedAsync(fx.AppName(secondName), second,
            "Join and Kick Community lock wait", wait.Token, first, gate);
        gate.Release.TrySetResult();
        if (joinFirst)
        {
            await Assert.ThrowsAsync<ConflictException>(() => first);
            await second;
        }
        else
        {
            await first;
            await second;
        }

        await using var check = fx.Context("join-kick-check");
        var member = await check.CommunityMembers.Include(x => x.Roles)
            .SingleAsync(x => x.CommunityId == data.Community && x.UserId == data.Member);
        if (joinFirst)
        {
            Assert.Equal(CommunityMemberStatus.Left, member.Status);
            Assert.Empty(member.Roles);
        }
        else
        {
            Assert.Equal(CommunityMemberStatus.Active, member.Status);
            Assert.Single(member.Roles);
            Assert.Equal(role.Id, member.Roles.Single().RoleId);
        }
    }

    [PostgreSqlTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task JoinAndBanSerializeInEitherLockOrder(bool joinFirst)
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var role = new CommunityRole { CommunityId = data.Community, Name = "join-ban-default", Position = 0, IsDefault = true };
        await using (var seed = fx.Context("join-ban-seed"))
        {
            seed.CommunityRoles.Add(role);
            await seed.CommunityMemberRoles.AddAsync(new CommunityMemberRole
                { CommunityId = data.Community, UserId = data.Member, RoleId = role.Id });
            var member = await seed.CommunityMembers.SingleAsync(x => x.CommunityId == data.Community && x.UserId == data.Member);
            member.Status = joinFirst ? CommunityMemberStatus.Left : CommunityMemberStatus.Active;
            member.LeftAt = joinFirst ? DateTime.UtcNow : null;
            await seed.SaveChangesAsync();
        }
        var gate = new Gate();
        Task first;
        Task second;
        string firstName;
        string secondName;
        if (joinFirst)
        {
            firstName = "join-ban-join-first"; secondName = "join-ban-ban-second";
            first = new CommunityMemberRepository(fx.Context(firstName),
                new IntegrationAuthorization(fx.Options("join-ban-join-auth"), gate, gateOnFirstAccess: true))
                .JoinAsync(data.Community, data.Member);
            await WaitForGateAsync(gate, first);
            second = new CommunityBanService(fx.Context(secondName),
                new IntegrationAuthorization(fx.Options("join-ban-ban-auth"), null), new NoopStorage())
                .BanAsync(data.Owner, data.Community, data.Member, new("race test", null), default);
        }
        else
        {
            firstName = "join-ban-ban-first"; secondName = "join-ban-join-second";
            first = new CommunityBanService(fx.Context(firstName),
                new IntegrationAuthorization(fx.Options("join-ban-ban-first-auth"), gate), new NoopStorage())
                .BanAsync(data.Owner, data.Community, data.Member, new("race test", null), default);
            await WaitForGateAsync(gate, first);
            Assert.True(await fx.IsCommunityRowLockedAsync(data.Community),
                $"Ban's post-lock barrier fired, but PostgreSQL allowed NOWAIT on Communities.Id={data.Community}.");
            await using (var beforeJoin = fx.Context("join-ban-before-join-check"))
                Assert.Equal(CommunityMemberStatus.Active, await beforeJoin.CommunityMembers
                    .Where(x => x.CommunityId == data.Community && x.UserId == data.Member)
                    .Select(x => x.Status).SingleAsync());
            second = new CommunityMemberRepository(fx.Context(secondName),
                new IntegrationAuthorization(fx.Options("join-ban-join-auth"), null)).JoinAsync(data.Community, data.Member);
        }
        using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await fx.WaitUntilBlockedAsync(fx.AppName(secondName), second,
            "Join and Ban Community lock wait", wait.Token, first, gate);
        gate.Release.TrySetResult();
        await first;
        if (joinFirst) await second;
        else await Assert.ThrowsAsync<ForbiddenException>(() => second);

        await using var check = fx.Context("join-ban-check");
        Assert.Equal(CommunityMemberStatus.Left, await check.CommunityMembers
            .Where(x => x.CommunityId == data.Community && x.UserId == data.Member).Select(x => x.Status).SingleAsync());
        Assert.True(await check.CommunityBans.AnyAsync(x => x.CommunityId == data.Community && x.UserId == data.Member
            && x.RevokedAt == null && (x.ExpiresAt == null || x.ExpiresAt > DateTime.UtcNow)));
        Assert.Empty(await check.CommunityMemberRoles.Where(x => x.CommunityId == data.Community && x.UserId == data.Member).ToArrayAsync());
    }

    [PostgreSqlFact]
    public async Task ConcurrentBookmarkSavesAndRemovesAreIdempotent()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var post = new Post { AuthorId = data.Owner, CommunityId = data.Community, Content = "bookmark race", Visibility = "PUBLIC" };
        await using (var seed = fx.Context("bookmark-seed"))
        {
            seed.Posts.Add(post);
            await seed.SaveChangesAsync();
        }

        var accessA = new SocialNetwork.Infrastructure.Identity.PostAccessService(fx.Context("bookmark-access-a"));
        var accessB = new SocialNetwork.Infrastructure.Identity.PostAccessService(fx.Context("bookmark-access-b"));
        var saveA = new SocialNetwork.Infrastructure.Content.Bookmarks.BookmarkService(fx.Context("bookmark-save-a"), accessA);
        var saveB = new SocialNetwork.Infrastructure.Content.Bookmarks.BookmarkService(fx.Context("bookmark-save-b"), accessB);
        await Task.WhenAll(saveA.SaveAsync(post.Id, data.Member, default), saveB.SaveAsync(post.Id, data.Member, default));
        await using (var check = fx.Context("bookmark-saved-check"))
            Assert.Equal(1, await check.Bookmarks.CountAsync(x => x.PostId == post.Id && x.UserId == data.Member));

        await Task.WhenAll(saveA.RemoveAsync(post.Id, data.Member, default), saveB.RemoveAsync(post.Id, data.Member, default));
        await using var removed = fx.Context("bookmark-removed-check");
        Assert.Equal(0, await removed.Bookmarks.CountAsync(x => x.PostId == post.Id && x.UserId == data.Member));
    }

    [PostgreSqlFact]
    public async Task BookmarkSaveThatLosesRaceToBanIsRejectedAfterCommunityLock()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var post = new Post { AuthorId = data.Owner, CommunityId = data.Community, Content = "bookmark ban race", Visibility = "PUBLIC" };
        await using (var seed = fx.Context("bookmark-ban-seed"))
        {
            seed.Posts.Add(post);
            await seed.SaveChangesAsync();
        }

        var gate = new Gate();
        var bookmarkDb = fx.Context("bookmark-ban-op");
        var bookmarkService = new SocialNetwork.Infrastructure.Content.Bookmarks.BookmarkService(bookmarkDb,
            new GatedPostAccess(new SocialNetwork.Infrastructure.Identity.PostAccessService(bookmarkDb), gate, pauseOnFirstCall: true));
        var saveTask = bookmarkService.SaveAsync(post.Id, data.Member, default);
        await WaitForGateAsync(gate, saveTask);
        await new CommunityBanService(fx.Context("bookmark-ban-ban-op"),
            new IntegrationAuthorization(fx.Options("bookmark-ban-auth"), null), new NoopStorage())
            .BanAsync(data.Owner, data.Community, data.Member, new("bookmark race", null), default);
        gate.Release.TrySetResult();
        await Assert.ThrowsAsync<NotFoundException>(() => saveTask);

        await using var check = fx.Context("bookmark-ban-check");
        Assert.False(await check.Bookmarks.AnyAsync(x => x.PostId == post.Id && x.UserId == data.Member));
        Assert.True(await check.CommunityBans.AnyAsync(x => x.CommunityId == data.Community && x.UserId == data.Member && x.RevokedAt == null));
        Assert.Null(await check.Posts.Where(x => x.Id == post.Id).Select(x => x.QuarantinedAt).SingleAsync());
    }

    [PostgreSqlFact]
    public async Task ConcurrentRoomReadUpdatesStayMonotonicAndUnreadSkipsOwnDeletedQuarantinedAndBannedMessages()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var other = new User { Email = $"{Guid.NewGuid():N}@test.invalid", Username = $"speaker{Guid.NewGuid():N}"[..20], PasswordHash = "x" };
        var start = DateTime.UtcNow.AddMinutes(-10);
        var first = new RoomMessage { RoomId = data.Room, SenderId = other.Id, Content = "first", CreatedAt = start };
        var later = new RoomMessage { RoomId = data.Room, SenderId = other.Id, Content = "later", CreatedAt = start.AddMinutes(1) };
        var own = new RoomMessage { RoomId = data.Room, SenderId = data.Member, Content = "own", CreatedAt = start.AddMinutes(2) };
        var deleted = new RoomMessage { RoomId = data.Room, SenderId = other.Id, Content = "deleted", CreatedAt = start.AddMinutes(3), DeletedAt = start.AddMinutes(4) };
        var quarantined = new RoomMessage { RoomId = data.Room, SenderId = other.Id, Content = "quarantined", CreatedAt = start.AddMinutes(4), QuarantinedAt = start.AddMinutes(5) };
        var bannedAuthor = new RoomMessage { RoomId = data.Room, SenderId = data.Owner, Content = "banned", CreatedAt = start.AddMinutes(5) };
        await using (var seed = fx.Context("read-state-seed"))
        {
            seed.Users.Add(other);
            seed.CommunityMembers.Add(new CommunityMember { CommunityId = data.Community, UserId = other.Id, Status = CommunityMemberStatus.Active });
            seed.RoomMessages.AddRange(first, later, own, deleted, quarantined, bannedAuthor);
            seed.CommunityBans.Add(new CommunityBan { CommunityId = data.Community, UserId = data.Owner, BannedById = data.Member, Reason = "read count fixture" });
            await seed.SaveChangesAsync();
        }

        var serviceA = MessageService(fx.Context("read-state-a"), fx.Options("read-state-auth-a"));
        var serviceB = MessageService(fx.Context("read-state-b"), fx.Options("read-state-auth-b"));
        Assert.Equal(2, await serviceA.UnreadCountAsync(data.Member, data.Room, default));
        await serviceA.MarkReadAsync(data.Member, data.Room, first.Id, default);
        Assert.Equal(1, await serviceA.UnreadCountAsync(data.Member, data.Room, default));

        await Task.WhenAll(
            serviceA.MarkReadAsync(data.Member, data.Room, first.Id, default),
            serviceB.MarkReadAsync(data.Member, data.Room, later.Id, default));
        await using var check = fx.Context("read-state-check");
        var state = await check.RoomReadStates.SingleAsync(x => x.RoomId == data.Room && x.UserId == data.Member);
        Assert.Equal(later.Id, state.LastReadMessageId);
        var persistedLaterCreatedAt = await check.RoomMessages.Where(x => x.Id == later.Id).Select(x => x.CreatedAt).SingleAsync();
        Assert.Equal(persistedLaterCreatedAt, state.LastReadCreatedAt);
        Assert.Equal(0, await serviceA.UnreadCountAsync(data.Member, data.Room, default));
    }

    [PostgreSqlFact]
    public async Task ReadStateRequestThatLosesRaceToBanCannotCommitOrExposeUnreadCount()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var message = new RoomMessage { RoomId = data.Room, SenderId = data.Owner, Content = "read target" };
        await using (var seed = fx.Context("read-ban-seed"))
        {
            seed.RoomMessages.Add(message);
            await seed.SaveChangesAsync();
        }

        var readGate = new Gate();
        var readDb = fx.Context("read-ban-operation");
        var readService = new RoomMessageService(readDb,
            new IntegrationAuthorization(fx.Options("read-ban-auth"), readGate, gateOnFirstAccess: true),
            new RealtimeEventPublisher(readDb, new NoopCoordinator()), new NoopStorage());
        var markTask = readService.MarkReadAsync(data.Member, data.Room, message.Id, default);
        await WaitForGateAsync(readGate, markTask);
        await new CommunityBanService(fx.Context("read-ban-ban-op"),
            new IntegrationAuthorization(fx.Options("read-ban-ban-auth"), null), new NoopStorage())
            .BanAsync(data.Owner, data.Community, data.Member, new("read state race", null), default);
        readGate.Release.TrySetResult();
        await Assert.ThrowsAsync<NotFoundException>(() => markTask);

        await using var check = fx.Context("read-ban-check");
        Assert.False(await check.RoomReadStates.AnyAsync(x => x.RoomId == data.Room && x.UserId == data.Member));
        Assert.False(await check.RealtimeOutboxMessages.AnyAsync(x => x.EventType == "RoomReadStateUpdated" && x.PayloadJson.Contains(data.Room.ToString())));
        Assert.Equal(CommunityMemberStatus.Left, await check.CommunityMembers.Where(x => x.CommunityId == data.Community && x.UserId == data.Member).Select(x => x.Status).SingleAsync());
        await Assert.ThrowsAsync<NotFoundException>(() => readService.UnreadCountAsync(data.Member, data.Room, default));
    }

    [PostgreSqlFact]
    public async Task ConcurrentRoomMessageReactionUpsertsAndRemovalsAreIdempotent()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var message = new RoomMessage { RoomId = data.Room, SenderId = data.Owner, Content = "reaction target" };
        await using (var seed = fx.Context("room-reaction-seed"))
        {
            seed.RoomMessages.Add(message);
            await seed.SaveChangesAsync();
        }

        var serviceA = MessageService(fx.Context("room-reaction-a"), fx.Options("room-reaction-auth-a"), grantMessageSend: false);
        var serviceB = MessageService(fx.Context("room-reaction-b"), fx.Options("room-reaction-auth-b"), grantMessageSend: false);
        await Task.WhenAll(
            serviceA.SetReactionAsync(data.Member, message.Id, "LIKE", default),
            serviceB.SetReactionAsync(data.Member, message.Id, "LIKE", default));
        await using (var check = fx.Context("room-reaction-saved-check"))
        {
            var row = await check.RoomMessageReactions.SingleAsync(x => x.MessageId == message.Id && x.UserId == data.Member);
            Assert.Equal("LIKE", row.Type);
        }

        await Task.WhenAll(
            serviceA.SetReactionAsync(data.Member, message.Id, null, default),
            serviceB.SetReactionAsync(data.Member, message.Id, null, default));
        await using var removed = fx.Context("room-reaction-removed-check");
        Assert.False(await removed.RoomMessageReactions.AnyAsync(x => x.MessageId == message.Id && x.UserId == data.Member));
    }

    [PostgreSqlFact]
    public async Task ConcurrentRoomPinningNeverExceedsTenActivePins()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var messages = Enumerable.Range(0, 11).Select(i => new RoomMessage
            { RoomId = data.Room, SenderId = data.Owner, Content = $"pin target {i}" }).ToArray();
        await using (var seed = fx.Context("pin-seed"))
        {
            seed.RoomMessages.AddRange(messages);
            await seed.SaveChangesAsync();
        }

        var attempts = messages.Select((message, index) => Task.Run(async () =>
        {
            var service = MessageService(fx.Context($"pin-op-{index}"), fx.Options($"pin-auth-{index}"));
            try
            {
                await service.PinAsync(data.Owner, message.Id, true, default);
                return true;
            }
            catch (BusinessRuleException)
            {
                return false;
            }
        }));
        var results = await Task.WhenAll(attempts);
        Assert.Equal(10, results.Count(x => x));
        Assert.Single(results, x => !x);
        await using var check = fx.Context("pin-final-check");
        Assert.Equal(10, await check.RoomMessagePins.CountAsync(x => x.RoomId == data.Room && x.RemovedAt == null && x.QuarantinedAt == null));
    }

    [PostgreSqlTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PrivateRoomGrantRevocationSerializesWithMessageCreation(bool revokeFirst)
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        await using (var setup = fx.Context("grant-revoke-setup"))
        {
            var room = await setup.Rooms.SingleAsync(x => x.Id == data.Room);
            room.IsPublic = false;
            setup.RoomMembers.Add(new RoomMember { RoomId = data.Room, UserId = data.Member, JoinedAt = DateTime.UtcNow });
            await setup.SaveChangesAsync();
        }

        var removalGate = revokeFirst ? new Gate() : null;
        var removalDb = fx.Context("grant-revoke-op");
        var grant = await removalDb.RoomMembers.SingleAsync(x => x.RoomId == data.Room && x.UserId == data.Member);
        var remove = () => new RoomMemberRepository(removalDb, new RealtimeEventPublisher(removalDb, new NoopCoordinator()),
            new IntegrationAuthorization(fx.Options("grant-revoke-auth"), removalGate, gateOnFirstPermission: revokeFirst))
            .RemoveAsync(grant, data.Owner);

        var messageGate = revokeFirst ? null : new Gate();
        var messageDb = fx.Context("grant-revoke-message-op");
        var service = new RoomMessageService(messageDb, new IntegrationAuthorization(fx.Options("grant-revoke-message-auth"), messageGate),
            new RealtimeEventPublisher(messageDb, new NoopCoordinator()), new NoopStorage());
        if (revokeFirst)
        {
            var removeTask = remove();
            await WaitForGateAsync(removalGate!, removeTask);
            var createTask = service.CreateAsync(data.Member, data.Room, new CreateRoomMessageRequest("grant race", null), [], default);
            await fx.WaitUntilBlockedAsync(fx.AppName("grant-revoke-message-op"), createTask,
                "message creation blocked behind grant revocation", default, removeTask, removalGate!);
            removalGate!.Release.TrySetResult();
            await removeTask;
            await Assert.ThrowsAsync<ForbiddenException>(() => createTask);
            await using var check = fx.Context("grant-revoke-final-check");
            Assert.False(await check.RoomMembers.AnyAsync(x => x.RoomId == data.Room && x.UserId == data.Member));
            Assert.False(await check.RoomMessages.AnyAsync(x => x.RoomId == data.Room && x.SenderId == data.Member && x.Content == "grant race"));
        }
        else
        {
            var createTask = service.CreateAsync(data.Member, data.Room, new CreateRoomMessageRequest("grant race", null), [], default);
            await WaitForGateAsync(messageGate!, createTask);
            var removeTask = remove();
            await fx.WaitUntilBlockedAsync(fx.AppName("grant-revoke-op"), removeTask,
                "grant revocation blocked behind message creation", default, createTask, messageGate!);
            messageGate!.Release.TrySetResult();
            var created = await createTask;
            await removeTask;
            await using var check = fx.Context("grant-revoke-final-check");
            Assert.False(await check.RoomMembers.AnyAsync(x => x.RoomId == data.Room && x.UserId == data.Member));
            Assert.NotNull(await check.RoomMessages.SingleOrDefaultAsync(x => x.Id == created.Id));
        }
    }

    [PostgreSqlFact]
    public async Task RoleAssignmentRejectsMembershipRemovedBeforeLockedRevalidation()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var role = new CommunityRole { CommunityId = data.Community, Name = "assignment-target", Position = 1 };
        await using (var seed = fx.Context("role-assignment-removal-seed"))
        {
            seed.CommunityRoles.Add(role);
            await seed.SaveChangesAsync();
        }
        await using (var memberDb = fx.Context("role-assignment-removal-member"))
            await memberDb.CommunityMembers.Where(x => x.CommunityId == data.Community && x.UserId == data.Member)
            .ExecuteUpdateAsync(x => x.SetProperty(m => m.Status, CommunityMemberStatus.Left)
                .SetProperty(m => m.LeftAt, DateTime.UtcNow));

        var assignmentDb = fx.Context("role-assignment-removal-operation");
        var repository = new CommunityMemberRepository(assignmentDb,
            new IntegrationAuthorization(fx.Options("role-assignment-removal-operation-auth"), null));
        await Assert.ThrowsAsync<BusinessRuleException>(() => repository.AssignRolesAsync(
            data.Community, data.Member, [role.Id], data.Owner));
        await using var check = fx.Context("role-assignment-removal-check");
        Assert.False(await check.CommunityMemberRoles.AnyAsync(x => x.CommunityId == data.Community && x.UserId == data.Member && x.RoleId == role.Id));
    }

    [PostgreSqlFact]
    public async Task RoleAssignmentRejectsMemberBannedBeforeLockedRevalidation()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var role = new CommunityRole { CommunityId = data.Community, Name = "assignment-target", Position = 1 };
        await using (var seed = fx.Context("role-assignment-ban-seed"))
        {
            seed.CommunityRoles.Add(role);
            await seed.SaveChangesAsync();
        }
        await new CommunityBanService(fx.Context("role-assignment-ban-operation"),
            new IntegrationAuthorization(fx.Options("role-assignment-ban-auth"), null), new NoopStorage())
            .BanAsync(data.Owner, data.Community, data.Member, new("role assignment race", null), default);

        var assignmentDb = fx.Context("role-assignment-ban-assign");
        var repository = new CommunityMemberRepository(assignmentDb,
            new IntegrationAuthorization(fx.Options("role-assignment-ban-assign-auth"), null));
        await Assert.ThrowsAsync<BusinessRuleException>(() => repository.AssignRolesAsync(
            data.Community, data.Member, [role.Id], data.Owner));
        await using var check = fx.Context("role-assignment-ban-check");
        Assert.False(await check.CommunityMemberRoles.AnyAsync(x => x.CommunityId == data.Community && x.UserId == data.Member && x.RoleId == role.Id));
    }

    [PostgreSqlTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommunityMembershipRemovalSerializesWithRoomMessageCreation(bool removeFirst)
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var memberDb = fx.Context("membership-remove-op");
        var member = await memberDb.CommunityMembers.SingleAsync(x => x.CommunityId == data.Community && x.UserId == data.Member);
        var removalGate = removeFirst ? new Gate() : null;
        var remove = () =>
        {
            member.Status = CommunityMemberStatus.Left;
            member.LeftAt = DateTime.UtcNow;
            return new CommunityMemberRepository(memberDb,
                new IntegrationAuthorization(fx.Options("membership-remove-auth"), removalGate, gateOnFirstPermission: removeFirst))
                .UpdateAsync(member, data.Owner, CommunityPermissions.CommunityMemberManage);
        };

        var messageGate = removeFirst ? null : new Gate();
        var messageDb = fx.Context("membership-message-op");
        var messageService = new RoomMessageService(messageDb,
            new IntegrationAuthorization(fx.Options("membership-message-auth"), messageGate),
            new RealtimeEventPublisher(messageDb, new NoopCoordinator()), new NoopStorage());
        if (removeFirst)
        {
            var removeTask = remove();
            await WaitForGateAsync(removalGate!, removeTask);
            var createTask = messageService.CreateAsync(data.Member, data.Room, new CreateRoomMessageRequest("membership race", null), [], default);
            await fx.WaitUntilBlockedAsync(fx.AppName("membership-message-op"), createTask,
                "message creation blocked behind membership removal", default, removeTask, removalGate!);
            removalGate!.Release.TrySetResult();
            await removeTask;
            await Assert.ThrowsAsync<ForbiddenException>(() => createTask);
            await using var check = fx.Context("membership-remove-final-check");
            Assert.Equal(CommunityMemberStatus.Left, await check.CommunityMembers.Where(x => x.CommunityId == data.Community && x.UserId == data.Member).Select(x => x.Status).SingleAsync());
            Assert.False(await check.RoomMessages.AnyAsync(x => x.RoomId == data.Room && x.SenderId == data.Member && x.Content == "membership race"));
        }
        else
        {
            var createTask = messageService.CreateAsync(data.Member, data.Room, new CreateRoomMessageRequest("membership race", null), [], default);
            await WaitForGateAsync(messageGate!, createTask);
            var removeTask = remove();
            await fx.WaitUntilBlockedAsync(fx.AppName("membership-remove-op"), removeTask,
                "membership removal blocked behind message creation", default, createTask, messageGate!);
            messageGate!.Release.TrySetResult();
            var created = await createTask;
            await removeTask;
            await using var check = fx.Context("membership-remove-final-check");
            Assert.Equal(CommunityMemberStatus.Left, await check.CommunityMembers.Where(x => x.CommunityId == data.Community && x.UserId == data.Member).Select(x => x.Status).SingleAsync());
            Assert.NotNull(await check.RoomMessages.SingleOrDefaultAsync(x => x.Id == created.Id));
        }
    }

    [PostgreSqlFact]
    public async Task RoomLifecycleUpdateAndDeletePreserveDependentDataConsistency()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var db = fx.Context("room-lifecycle-op");
        var publisher = new RealtimeEventPublisher(db, new NoopCoordinator());
        var authorization = new IntegrationAuthorization(fx.Options("room-lifecycle-auth"), null);
        var rooms = new RoomRepository(db, publisher, authorization);
        var room = new Room { CommunityId = data.Community, Name = "private-audit", IsPublic = true };
        await rooms.AddAsync(room, data.Owner);
        room.IsPublic = false;
        room.Name = "private-audit-updated";
        await rooms.UpdateAsync(room, data.Owner);
        Assert.False(await db.Rooms.Where(x => x.Id == room.Id).Select(x => x.IsPublic).SingleAsync());
        Assert.Equal("private-audit-updated", await db.Rooms.Where(x => x.Id == room.Id).Select(x => x.Name).SingleAsync());

        var grantPublisher = new RealtimeEventPublisher(db, new NoopCoordinator());
        await new RoomMemberRepository(db, grantPublisher, authorization).AddAsync(
            new RoomMember { RoomId = room.Id, UserId = data.Member, JoinedAt = DateTime.UtcNow }, data.Owner);
        var message = new RoomMessage { RoomId = room.Id, SenderId = data.Owner, Content = "dependent" };
        db.RoomMessages.Add(message);
        await db.SaveChangesAsync();
        db.RoomMessageAttachments.Add(new RoomMessageAttachment { RoomMessageId = message.Id, StorageKey = "audit/object", FileType = "image/png" });
        db.RoomMessageReactions.Add(new RoomMessageReaction { MessageId = message.Id, UserId = data.Member, Type = "LIKE" });
        db.RoomMessagePins.Add(new RoomMessagePin { RoomId = room.Id, MessageId = message.Id, PinnedById = data.Owner });
        db.RoomReadStates.Add(new RoomReadState { RoomId = room.Id, UserId = data.Member, LastReadMessageId = message.Id, LastReadCreatedAt = message.CreatedAt });
        await db.SaveChangesAsync();

        await rooms.DeleteAsync(room, data.Owner);
        await using var check = fx.Context("room-lifecycle-check");
        Assert.False(await check.Rooms.AnyAsync(x => x.Id == room.Id));
        Assert.False(await check.RoomMembers.AnyAsync(x => x.RoomId == room.Id));
        Assert.False(await check.RoomMessages.AnyAsync(x => x.Id == message.Id));
        Assert.False(await check.RoomMessageAttachments.AnyAsync(x => x.RoomMessageId == message.Id));
        Assert.False(await check.RoomMessageReactions.AnyAsync(x => x.MessageId == message.Id));
        Assert.False(await check.RoomMessagePins.AnyAsync(x => x.RoomId == room.Id));
        Assert.False(await check.RoomReadStates.AnyAsync(x => x.RoomId == room.Id));
    }

    [PostgreSqlFact]
    public async Task RoomUpdateRebasesOnlyRequestedFieldsAfterCommunityLock()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var staleDb = fx.Context("room-rebase-stale");
        var room = await staleDb.Rooms.SingleAsync(x => x.Id == data.Room);
        await using (var concurrent = fx.Context("room-rebase-concurrent"))
        {
            var current = await concurrent.Rooms.SingleAsync(x => x.Id == data.Room);
            current.Status = "ARCHIVED";
            await concurrent.SaveChangesAsync();
        }

        room.Name = "rebased room name";
        var publisher = new RealtimeEventPublisher(staleDb, new NoopCoordinator());
        await new RoomRepository(staleDb, publisher, new IntegrationAuthorization(fx.Options("room-rebase-auth"), null))
            .UpdateAsync(room, data.Owner);

        await using var check = fx.Context("room-rebase-check");
        var actual = await check.Rooms.SingleAsync(x => x.Id == data.Room);
        Assert.Equal("rebased room name", actual.Name);
        Assert.Equal("ARCHIVED", actual.Status);
    }

    [PostgreSqlFact]
    public async Task RoomUpdateFailureAfterLockRollsBackRoomAndOutboxChanges()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var db = fx.Context("room-update-rollback", new ThrowOnSecondSave());
        var room = await db.Rooms.SingleAsync(x => x.Id == data.Room);
        room.Name = "must roll back";
        var repo = new RoomRepository(db, new RealtimeEventPublisher(db, new NoopCoordinator()),
            new IntegrationAuthorization(fx.Options("room-update-rollback-auth"), null));

        await Assert.ThrowsAsync<InvalidOperationException>(() => repo.UpdateAsync(room, data.Owner));
        await using var check = fx.Context("room-update-rollback-check");
        Assert.NotEqual("must roll back", await check.Rooms.Where(x => x.Id == data.Room).Select(x => x.Name).SingleAsync());
        Assert.False(await check.RealtimeOutboxMessages.AnyAsync(x => x.PayloadJson.Contains(data.Room.ToString())
            && x.EventType.StartsWith("Room")));
    }

    [PostgreSqlTheory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task MessageEditOrDeleteAndBanSerializeInEitherLockOrder(bool banFirst, bool edit)
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var message = new RoomMessage { RoomId = data.Room, SenderId = data.Member, Content = "before" };
        await using (var seed = fx.Context("edit-delete-ban-seed"))
        {
            seed.RoomMessages.Add(message);
            await seed.SaveChangesAsync();
        }

        var operationGate = banFirst ? null : new Gate();
        var operationDb = fx.Context("message-edit-delete-op");
        var operationService = new RoomMessageService(operationDb,
            new IntegrationAuthorization(fx.Options("message-edit-delete-auth"), operationGate,
                gateOnSecondRoomAccess: operationGate is not null),
            new RealtimeEventPublisher(operationDb, new NoopCoordinator()), new NoopStorage());
        var banGate = banFirst ? new Gate() : null;
        var banService = new CommunityBanService(fx.Context("message-edit-delete-ban-op"),
            new IntegrationAuthorization(fx.Options("message-edit-delete-ban-auth"), banGate), new NoopStorage());
        await using var baseline = fx.Context("message-edit-delete-baseline");
        var notificationsBefore = await baseline.Notifications.CountAsync();
        var messageEventsBefore = await baseline.RealtimeOutboxMessages.CountAsync(x =>
            (x.EventType == "MessageUpdated" || x.EventType == "MessageDeleted") && x.PayloadJson.Contains(message.Id.ToString()));

        Task Operation() => edit
            ? operationService.EditAsync(data.Member, message.Id, new UpdateRoomMessageRequest("after"), default)
            : operationService.DeleteAsync(data.Member, message.Id, default);

        if (banFirst)
        {
            var banTask = banService.BanAsync(data.Owner, data.Community, data.Member, new("test", null), default);
            await WaitForGateAsync(banGate!, banTask);
            var operationTask = Operation();
            await fx.WaitUntilBlockedAsync(fx.AppName("message-edit-delete-op"), operationTask,
                "Message edit/delete blocked behind Ban", default, banTask, banGate!);
            banGate!.Release.TrySetResult();
            await banTask;
            await Assert.ThrowsAsync<NotFoundException>(() => operationTask);

            await using var check = fx.Context("message-edit-delete-ban-first-check");
            var row = await check.RoomMessages.SingleAsync(x => x.Id == message.Id);
            Assert.NotNull(row.QuarantinedAt);
            Assert.Null(row.DeletedAt);
            Assert.Equal("before", row.Content);
            Assert.Equal(messageEventsBefore, await check.RealtimeOutboxMessages.CountAsync(x =>
                (x.EventType == "MessageUpdated" || x.EventType == "MessageDeleted") && x.PayloadJson.Contains(message.Id.ToString())));
            Assert.Equal(notificationsBefore, await check.Notifications.CountAsync());
        }
        else
        {
            var operationTask = Operation();
            await WaitForGateAsync(operationGate!, operationTask);
            var banTask = banService.BanAsync(data.Owner, data.Community, data.Member, new("test", null), default);
            await fx.WaitUntilBlockedAsync(fx.AppName("message-edit-delete-ban-op"), banTask,
                "Ban blocked behind Message edit/delete", default, operationTask, operationGate!);
            operationGate!.Release.TrySetResult();
            await operationTask;
            await banTask;

            await using var check = fx.Context("message-edit-delete-action-first-check");
            var row = await check.RoomMessages.SingleAsync(x => x.Id == message.Id);
            Assert.NotNull(row.QuarantinedAt);
            Assert.Equal(edit ? "after" : "before", row.Content);
            if (edit) Assert.Null(row.DeletedAt); else Assert.NotNull(row.DeletedAt);
            Assert.Equal(messageEventsBefore + 1, await check.RealtimeOutboxMessages.CountAsync(x =>
                x.EventType == (edit ? "MessageUpdated" : "MessageDeleted") && x.PayloadJson.Contains(message.Id.ToString())));
            Assert.Equal(notificationsBefore, await check.Notifications.CountAsync());
        }
    }

    [PostgreSqlTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConcurrentBanAndMessageEditOrDeleteLeaveConsistentState(bool edit)
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var message = new RoomMessage { RoomId = data.Room, SenderId = data.Member, Content = "before" };
        await using (var seed = fx.Context("simultaneous-ban-message-seed"))
        {
            seed.RoomMessages.Add(message);
            await seed.SaveChangesAsync();
        }
        var operationDb = fx.Context("simultaneous-message-op");
        var operationService = new RoomMessageService(operationDb,
            new IntegrationAuthorization(fx.Options("simultaneous-message-auth"), null),
            new RealtimeEventPublisher(operationDb, new NoopCoordinator()), new NoopStorage());
        var banService = new CommunityBanService(fx.Context("simultaneous-ban-op"),
            new IntegrationAuthorization(fx.Options("simultaneous-ban-auth"), null), new NoopStorage());
        await using var baseline = fx.Context("simultaneous-baseline");
        var notificationsBefore = await baseline.Notifications.CountAsync();
        var messageEventsBefore = await baseline.RealtimeOutboxMessages.CountAsync(x =>
            (x.EventType == "MessageUpdated" || x.EventType == "MessageDeleted") && x.PayloadJson.Contains(message.Id.ToString()));
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task operationTask = Task.Run(async () =>
        {
            await start.Task;
            if (edit) await operationService.EditAsync(data.Member, message.Id, new UpdateRoomMessageRequest("after"), default);
            else await operationService.DeleteAsync(data.Member, message.Id, default);
        });
        var banTask = Task.Run(async () =>
        {
            await start.Task;
            await banService.BanAsync(data.Owner, data.Community, data.Member, new("test", null), default);
        });
        start.TrySetResult();
        Exception? operationFailure = null;
        try { await operationTask; }
        catch (Exception ex) when (ex is NotFoundException or ForbiddenException) { operationFailure = ex; }
        await banTask;

        await using var check = fx.Context("simultaneous-ban-message-check");
        var row = await check.RoomMessages.SingleAsync(x => x.Id == message.Id);
        Assert.NotNull(row.QuarantinedAt);
        Assert.Equal(operationFailure is null ? edit ? "after" : "before" : "before", row.Content);
        if (operationFailure is null && !edit) Assert.NotNull(row.DeletedAt);
        else Assert.Null(row.DeletedAt);
        Assert.Equal(messageEventsBefore + (operationFailure is null ? 1 : 0), await check.RealtimeOutboxMessages.CountAsync(x =>
            x.EventType == (edit ? "MessageUpdated" : "MessageDeleted") && x.PayloadJson.Contains(message.Id.ToString())));
        Assert.Equal(notificationsBefore, await check.Notifications.CountAsync());
    }

    [PostgreSqlTheory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task MessageOrReplyAndBanSerializeInEitherLockOrder(bool banFirst, bool reply)
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        Guid? createdId = null;
        if (reply)
        {
            var parent = new RoomMessage { RoomId = data.Room, SenderId = data.Owner, Content = "parent" };
            await using var seed = fx.Context("seed"); seed.RoomMessages.Add(parent); await seed.SaveChangesAsync(); createdId = parent.Id;
        }

        var messageGate = banFirst ? null : new Gate();
        var messageAuth = new IntegrationAuthorization(fx.Options("message-auth"), messageGate);
        var messageDb = fx.Context("message-op");
        var messageService = new RoomMessageService(messageDb, messageAuth,
            new RealtimeEventPublisher(messageDb, new NoopCoordinator()), new NoopStorage());
        var banGate = banFirst ? new Gate() : null;
        var banDb = fx.Context("ban-op");
        var banService = new CommunityBanService(banDb, new IntegrationAuthorization(fx.Options("ban-auth"), banGate), new NoopStorage());

        var request = new CreateRoomMessageRequest(reply ? "reply body" : "message body", createdId);
        await using var baselineDb = fx.Context("baseline");
        var baselineNotifications = await baselineDb.Notifications.CountAsync();
        var baselineRoomOutbox = await baselineDb.RealtimeOutboxMessages.CountAsync(x => x.PayloadJson.Contains(data.Room.ToString()));
        if (banFirst)
        {
            var banTask = banService.BanAsync(data.Owner, data.Community, data.Member, new("test", null), default);
            await WaitForGateAsync(banGate!, banTask);
            var createTask = messageService.CreateAsync(data.Member, data.Room, request, [], default);
            await fx.WaitUntilBlockedAsync(fx.AppName("message-op"), createTask, "message create blocked behind Ban", default, banTask, banGate!);
            banGate!.Release.TrySetResult();
            await banTask;
            await Assert.ThrowsAsync<ForbiddenException>(() => createTask);
            await using var check = fx.Context("assert");
            Assert.Equal(0, await check.RoomMessages.CountAsync(x => x.RoomId == data.Room && (createdId == null || x.Id != createdId)));
            Assert.Equal(0, await check.RealtimeOutboxMessages.CountAsync(x => x.EventType == "MessageCreated" && x.PayloadJson.Contains(data.Room.ToString())));
            Assert.Equal(0, await check.RoomMessageAttachments.CountAsync(x => x.RoomMessage.RoomId == data.Room && x.RoomMessage.SenderId == data.Member));
            Assert.Equal(baselineNotifications, await check.Notifications.CountAsync());
            Assert.Equal(baselineRoomOutbox, await check.RealtimeOutboxMessages.CountAsync(x => x.PayloadJson.Contains(data.Room.ToString())));
        }
        else
        {
            var createTask = messageService.CreateAsync(data.Member, data.Room, request, [], default);
            await WaitForGateAsync(messageGate!, createTask);
            var banTask = banService.BanAsync(data.Owner, data.Community, data.Member, new("test", null), default);
            await fx.WaitUntilBlockedAsync(fx.AppName("ban-op"), banTask, "Ban blocked behind message commit", default, createTask, messageGate!);
            messageGate!.Release.TrySetResult();
            var created = await createTask;
            await banTask;
            await using var check = fx.Context("assert");
            var row = await check.RoomMessages.SingleAsync(x => x.Id == created.Id);
            Assert.NotNull(row.QuarantinedAt);
            if (reply)
                Assert.NotNull(await check.Notifications.Where(x => x.ReferenceId == created.Id && x.ReferenceType == "ROOM_MESSAGE").Select(x => x.SuppressedAt).SingleAsync());
            Assert.Empty(await messageService.HistoryAsync(data.Owner, data.Room, null, null, 20, default)
                .ContinueWith(t => t.Result.Items.Where(x => x.Id == created.Id).ToArray()));
            await banService.UnbanAsync(data.Owner, data.Community, data.Member, default);
            Assert.False(await check.RoomMessages.AnyAsync(x => x.Id == created.Id && x.QuarantinedAt == null));
        }
    }

    [PostgreSqlTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommunityPostCreationSerializesWithBan(bool banFirst)
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var gate = banFirst ? null : new Gate();
        var postDb = fx.Context("post-op");
        var postService = new PostService(new PostRepository(postDb), new SocialNetwork.Infrastructure.Identity.PostAccessService(postDb),
            new IntegrationAuthorization(fx.Options("post-auth"), gate, gateOnAccess: true));
        await using var baseline = fx.Context("post-baseline");
        var outboxBefore = await baseline.RealtimeOutboxMessages.CountAsync();
        var notificationsBefore = await baseline.Notifications.CountAsync();
        var banGate = banFirst ? new Gate() : null;
        var banService = new CommunityBanService(fx.Context("post-ban-op"), new IntegrationAuthorization(fx.Options("post-ban-auth"), banGate), new NoopStorage());
        if (banFirst)
        {
            var banTask = banService.BanAsync(data.Owner, data.Community, data.Member, new("test", null), default);
            await WaitForGateAsync(banGate!, banTask);
            var createTask = postService.CreateAsync(data.Member, new CreatePostRequest { Content = "after ban", CommunityId = data.Community });
            await fx.WaitUntilBlockedAsync(fx.AppName("post-op"), createTask, "Post create blocked behind Ban", default, banTask, banGate!);
            banGate!.Release.TrySetResult(); await banTask;
            await Assert.ThrowsAsync<ForbiddenException>(() => createTask);
            await using var check = fx.Context("post-check");
            Assert.Empty(await check.Posts.Where(x => x.CommunityId == data.Community && x.AuthorId == data.Member).ToListAsync());
            Assert.Equal(outboxBefore, await check.RealtimeOutboxMessages.CountAsync());
            Assert.Equal(notificationsBefore, await check.Notifications.CountAsync());
        }
        else
        {
            var createTask = postService.CreateAsync(data.Member, new CreatePostRequest { Content = "before ban", CommunityId = data.Community });
            await WaitForGateAsync(gate!, createTask);
            var banTask = banService.BanAsync(data.Owner, data.Community, data.Member, new("test", null), default);
            await fx.WaitUntilBlockedAsync(fx.AppName("post-ban-op"), banTask, "Ban blocked behind Post commit", default, createTask, gate!);
            gate!.Release.TrySetResult(); var created = await createTask; await banTask;
            await using var check = fx.Context("post-check");
            Assert.NotNull(await check.Posts.Where(x => x.Id == created.Id).Select(x => x.QuarantinedAt).SingleAsync());
            Assert.Equal(outboxBefore, await check.RealtimeOutboxMessages.CountAsync());
            Assert.Equal(notificationsBefore, await check.Notifications.CountAsync());
        }
    }

    [PostgreSqlTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommunityPostWithMediaCreationSerializesWithBan(bool banFirst)
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var gate = banFirst ? null : new Gate();
        var postDb = fx.Context("post-media-op");
        var postAuth = new IntegrationAuthorization(fx.Options("post-media-auth"), gate, gateOnAccess: true);
        var postService = new PostService(new PostRepository(postDb), new SocialNetwork.Infrastructure.Identity.PostAccessService(postDb), postAuth);
        var mediaService = new SocialNetwork.Infrastructure.Content.Media.PostMediaService(postDb, new NoopStorage(),
            new SocialNetwork.Infrastructure.Identity.PostAccessService(postDb), postService, NullLogger<SocialNetwork.Infrastructure.Content.Media.PostMediaService>.Instance, postAuth);
        var banGate = banFirst ? new Gate() : null;
        var banService = new CommunityBanService(fx.Context("post-media-ban-op"), new IntegrationAuthorization(fx.Options("post-media-ban-auth"), banGate), new NoopStorage());
        var request = new CreatePostRequest { Content = "image post", CommunityId = data.Community };
        var png = new FileUploadRequest(new MemoryStream(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }), "image.png", "image/png", 8);
        if (banFirst)
        {
            var banTask = banService.BanAsync(data.Owner, data.Community, data.Member, new("test", null), default);
            await WaitForGateAsync(banGate!, banTask);
            var createTask = mediaService.CreatePostWithMediaAsync(data.Member, request, [png], new Uri("https://test.invalid"), default);
            await fx.WaitUntilBlockedAsync(fx.AppName("post-media-op"), createTask, "Post with media blocked behind Ban", default, banTask, banGate!);
            banGate!.Release.TrySetResult(); await banTask;
            await Assert.ThrowsAsync<ForbiddenException>(() => createTask);
            await using var check = fx.Context("post-media-check");
            Assert.Empty(await check.Posts.Where(x => x.CommunityId == data.Community && x.AuthorId == data.Member).ToListAsync());
            Assert.Empty(await check.PostMedia.Where(x => x.Post.AuthorId == data.Member).ToListAsync());
        }
        else
        {
            var createTask = mediaService.CreatePostWithMediaAsync(data.Member, request, [png], new Uri("https://test.invalid"), default);
            await WaitForGateAsync(gate!, createTask);
            var banTask = banService.BanAsync(data.Owner, data.Community, data.Member, new("test", null), default);
            await fx.WaitUntilBlockedAsync(fx.AppName("post-media-ban-op"), banTask, "Ban blocked behind Post media commit", default, createTask, gate!);
            gate!.Release.TrySetResult(); var created = await createTask; await banTask;
            await using var check = fx.Context("post-media-check");
            Assert.NotNull(await check.Posts.Where(x => x.Id == created.Id).Select(x => x.QuarantinedAt).SingleAsync());
            Assert.Equal(1, await check.PostMedia.CountAsync(x => x.PostId == created.Id));
        }
    }

    [PostgreSqlTheory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CommunityCommentAndReplyCreationSerializeWithBan(bool banFirst, bool isReply)
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var post = new Post { AuthorId = data.Owner, CommunityId = data.Community, Content = "discussion", Visibility = "PUBLIC" };
        Comment? parent = null;
        await using (var seed = fx.Context("comment-seed"))
        {
            seed.Posts.Add(post);
            if (isReply) { parent = new Comment { PostId = post.Id, AuthorId = data.Owner, Content = "root" }; seed.Comments.Add(parent); }
            await seed.SaveChangesAsync();
            Assert.Equal(data.Community, await seed.Posts.Where(x => x.Id == post.Id).Select(x => x.CommunityId).SingleAsync());
        }
        var gate = new Gate();
        var commentDb = fx.Context("comment-op");
        var access = new GatedPostAccess(new SocialNetwork.Infrastructure.Identity.PostAccessService(commentDb), gate, pauseOnFirstCall: banFirst);
        var commentService = new CommentService(commentDb, access);
        var banGate = banFirst ? new Gate() : null;
        var banService = new CommunityBanService(fx.Context("comment-ban-op"), new IntegrationAuthorization(fx.Options("comment-ban-auth"), banGate), new NoopStorage());
        var request = new CreateCommentRequest { Content = isReply ? "reply" : "comment", ParentCommentId = parent?.Id };
        await using var baseline = fx.Context("comment-baseline");
        var outboxBefore = await baseline.RealtimeOutboxMessages.CountAsync();
        var notificationsBefore = await baseline.Notifications.CountAsync();
        if (banFirst)
        {
            var banTask = banService.BanAsync(data.Owner, data.Community, data.Member, new("test", null), default);
            await WaitForGateAsync(banGate!, banTask);
            Assert.True(await fx.IsCommunityRowLockedAsync(data.Community),
                $"Ban's post-lock barrier fired, but PostgreSQL allowed NOWAIT on Communities.Id={data.Community}.");
            var createTask = commentService.CreateAsync(post.Id, data.Member, request, default);
            await WaitForGateAsync(gate, createTask);
            gate.Release.TrySetResult();
            await fx.WaitUntilBlockedAsync(fx.AppName("comment-op"), createTask, "Comment/reply create blocked behind Ban", default, banTask, banGate!, gate);
            banGate!.Release.TrySetResult(); await banTask;
            await Assert.ThrowsAsync<NotFoundException>(() => createTask);
            await using var check = fx.Context("comment-check");
            Assert.Empty(await check.Comments.Where(x => x.PostId == post.Id && x.AuthorId == data.Member).ToListAsync());
            Assert.Equal(outboxBefore, await check.RealtimeOutboxMessages.CountAsync());
            Assert.Equal(notificationsBefore, await check.Notifications.CountAsync());
        }
        else
        {
            var createTask = commentService.CreateAsync(post.Id, data.Member, request, default);
            await WaitForGateAsync(gate!, createTask);
            var banTask = banService.BanAsync(data.Owner, data.Community, data.Member, new("test", null), default);
            await fx.WaitUntilBlockedAsync(fx.AppName("comment-ban-op"), banTask, "Ban blocked behind Comment/reply commit", default, createTask, gate);
            gate!.Release.TrySetResult(); var created = await createTask; await banTask;
            await using var check = fx.Context("comment-check");
            Assert.NotNull(await check.Comments.Where(x => x.Id == created.Id).Select(x => x.QuarantinedAt).SingleAsync());
            Assert.Equal(outboxBefore, await check.RealtimeOutboxMessages.CountAsync());
            Assert.Equal(notificationsBefore, await check.Notifications.CountAsync());
        }
    }

    [PostgreSqlTheory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CommunityPostAndCommentReactionsSerializeWithBan(bool banFirst, bool targetComment)
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var post = new Post { AuthorId = data.Member, CommunityId = data.Community, Content = "reaction target", Visibility = "PUBLIC" };
        Comment? comment = null;
        await using (var seed = fx.Context("reaction-seed"))
        {
            seed.Posts.Add(post);
            if (targetComment) { comment = new Comment { PostId = post.Id, AuthorId = data.Member, Content = "comment" }; seed.Comments.Add(comment); }
            await seed.SaveChangesAsync();
        }
        var gate = banFirst ? null : new Gate();
        var operationDb = fx.Context("reaction-op");
        var gatedAccess = new GatedPostAccess(new SocialNetwork.Infrastructure.Identity.PostAccessService(operationDb), gate);
        var banGate = banFirst ? new Gate() : null;
        var banService = new CommunityBanService(fx.Context("reaction-ban-op"), new IntegrationAuthorization(fx.Options("reaction-ban-auth"), banGate), new NoopStorage());
        Func<Task> operation = targetComment
            ? () => new SocialNetwork.Infrastructure.Content.Reactions.CommentReactionService(operationDb, gatedAccess)
                .SetAsync(comment!.Id, data.Owner, new SetPostReactionRequest("LIKE"), default)
            : () => new SocialNetwork.Infrastructure.Content.Reactions.PostReactionService(operationDb, gatedAccess)
                .SetAsync(post.Id, data.Owner, new SetPostReactionRequest("LIKE"), default);
        if (banFirst)
        {
            var banTask = banService.BanAsync(data.Owner, data.Community, data.Member, new("test", null), default);
            await WaitForGateAsync(banGate!, banTask);
            var reactionTask = operation();
            await fx.WaitUntilBlockedAsync(fx.AppName("reaction-op"), reactionTask, "Reaction blocked behind Ban", default, banTask, banGate!);
            banGate!.Release.TrySetResult(); await banTask;
            await Assert.ThrowsAsync<NotFoundException>(() => reactionTask);
            await using var check = fx.Context("reaction-check");
            Assert.Equal(0, targetComment
                ? await check.CommentReactions.CountAsync(x => x.CommentId == comment!.Id && x.UserId == data.Owner)
                : await check.PostReactions.CountAsync(x => x.PostId == post.Id && x.UserId == data.Owner));
        }
        else
        {
            var reactionTask = operation();
            await WaitForGateAsync(gate!, reactionTask);
            var banTask = banService.BanAsync(data.Owner, data.Community, data.Member, new("test", null), default);
            await fx.WaitUntilBlockedAsync(fx.AppName("reaction-ban-op"), banTask, "Ban blocked behind reaction commit", default, reactionTask, gate!);
            gate!.Release.TrySetResult(); await reactionTask; await banTask;
            await using var check = fx.Context("reaction-check");
            Assert.NotNull(await check.Posts.Where(x => x.Id == post.Id).Select(x => x.QuarantinedAt).SingleAsync());
            Assert.Equal(1, targetComment
                ? await check.CommentReactions.CountAsync(x => x.CommentId == comment!.Id && x.UserId == data.Owner)
                : await check.PostReactions.CountAsync(x => x.PostId == post.Id && x.UserId == data.Owner));
        }
    }

    [PostgreSqlFact]
    public async Task FailedCommunityPostCreationRollsBackAndReleasesLock()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var failingDb = fx.Context("post-fail", new ThrowOnSave());
        var failing = new PostService(new PostRepository(failingDb), new SocialNetwork.Infrastructure.Identity.PostAccessService(failingDb),
            new IntegrationAuthorization(fx.Options("post-fail-auth"), null));
        await Assert.ThrowsAsync<InvalidOperationException>(() => failing.CreateAsync(data.Member,
            new CreatePostRequest { Content = "rollback", CommunityId = data.Community }));
        await using (var check = fx.Context("post-rollback-check"))
        {
            Assert.Empty(await check.Posts.Where(x => x.CommunityId == data.Community && x.AuthorId == data.Member).ToListAsync());
            Assert.Equal(CommunityMemberStatus.Active, await check.CommunityMembers.Where(x => x.CommunityId == data.Community && x.UserId == data.Member).Select(x => x.Status).SingleAsync());
        }
        var retryDb = fx.Context("post-retry");
        var retry = new PostService(new PostRepository(retryDb), new SocialNetwork.Infrastructure.Identity.PostAccessService(retryDb),
            new IntegrationAuthorization(fx.Options("post-retry-auth"), null));
        await retry.CreateAsync(data.Member, new CreatePostRequest { Content = "after rollback", CommunityId = data.Community });
    }

    [PostgreSqlFact]
    public async Task FailedCommunityCommentCreationRollsBackAndReleasesLock()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var post = new Post { AuthorId = data.Owner, CommunityId = data.Community, Content = "discussion", Visibility = "PUBLIC" };
        await using (var seed = fx.Context("comment-rollback-seed")) { seed.Posts.Add(post); await seed.SaveChangesAsync(); }
        var failingDb = fx.Context("comment-fail", new ThrowOnSave());
        var failing = new CommentService(failingDb, new SocialNetwork.Infrastructure.Identity.PostAccessService(failingDb));
        await Assert.ThrowsAsync<InvalidOperationException>(() => failing.CreateAsync(post.Id, data.Member, new CreateCommentRequest { Content = "rollback" }, default));
        await using (var check = fx.Context("comment-rollback-check"))
        {
            Assert.Empty(await check.Comments.Where(x => x.PostId == post.Id).ToListAsync());
            Assert.Equal(CommunityMemberStatus.Active, await check.CommunityMembers.Where(x => x.CommunityId == data.Community && x.UserId == data.Member).Select(x => x.Status).SingleAsync());
        }
        var retryDb = fx.Context("comment-retry");
        var retry = new CommentService(retryDb, new SocialNetwork.Infrastructure.Identity.PostAccessService(retryDb));
        await retry.CreateAsync(post.Id, data.Member, new CreateCommentRequest { Content = "after rollback" }, default);
    }

    [PostgreSqlFact]
    public async Task UnbanLeavesCommunityPostsAndCommentsQuarantinedUntilExplicitRestore()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var post = new Post { AuthorId = data.Member, CommunityId = data.Community, Content = "post", Visibility = "PUBLIC" };
        var comment = new Comment { AuthorId = data.Member, Post = post, Content = "comment" };
        await using (var seed = fx.Context("restore-seed")) { seed.Posts.Add(post); seed.Comments.Add(comment); await seed.SaveChangesAsync(); }
        var moderation = new CommunityBanService(fx.Context("restore-ban"), new IntegrationAuthorization(fx.Options("restore-auth"), null), new NoopStorage());
        await moderation.BanAsync(data.Owner, data.Community, data.Member, new("test", null), default);
        await moderation.UnbanAsync(data.Owner, data.Community, data.Member, default);
        await using (var check = fx.Context("restore-check"))
        {
            Assert.NotNull(await check.Posts.Where(x => x.Id == post.Id).Select(x => x.QuarantinedAt).SingleAsync());
            Assert.NotNull(await check.Comments.Where(x => x.Id == comment.Id).Select(x => x.QuarantinedAt).SingleAsync());
            Assert.Equal(CommunityMemberStatus.Left, await check.CommunityMembers.Where(x => x.CommunityId == data.Community && x.UserId == data.Member).Select(x => x.Status).SingleAsync());
        }
        await moderation.RestorePostAsync(data.Owner, data.Community, post.Id, default);
        await moderation.RestoreCommentAsync(data.Owner, data.Community, comment.Id, default);
        await using var restored = fx.Context("restored-check");
        Assert.Null(await restored.Posts.Where(x => x.Id == post.Id).Select(x => x.QuarantinedAt).SingleAsync());
        Assert.Null(await restored.Comments.Where(x => x.Id == comment.Id).Select(x => x.QuarantinedAt).SingleAsync());
        Assert.Equal(CommunityMemberStatus.Left, await restored.CommunityMembers.Where(x => x.CommunityId == data.Community && x.UserId == data.Member).Select(x => x.Status).SingleAsync());
    }

    [PostgreSqlFact]
    public async Task RoomMessageRestoreRequiresUnbanAndDoesNotRestoreMemberAccess()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var message = new RoomMessage { RoomId = data.Room, SenderId = data.Member, Content = "moderated message" };
        var memberPinnedMessage = new RoomMessage { RoomId = data.Room, SenderId = data.Member, Content = "member pinned" };
        await using (var seed = fx.Context("message-restore-seed"))
        {
            var room = await seed.Rooms.SingleAsync(x => x.Id == data.Room);
            room.IsPublic = false;
            seed.RoomMembers.Add(new RoomMember { RoomId = data.Room, UserId = data.Member });
            seed.RoomMessages.AddRange(message, memberPinnedMessage);
            seed.RoomMessageReactions.AddRange(
                new RoomMessageReaction { MessageId = message.Id, UserId = data.Member, Type = "LIKE" },
                new RoomMessageReaction { MessageId = message.Id, UserId = data.Owner, Type = "LIKE" });
            seed.RoomMessagePins.AddRange(
                new RoomMessagePin { RoomId = data.Room, MessageId = memberPinnedMessage.Id, PinnedById = data.Member },
                new RoomMessagePin { RoomId = data.Room, MessageId = message.Id, PinnedById = data.Owner });
            await seed.SaveChangesAsync();
        }

        var service = new CommunityBanService(fx.Context("message-restore-moderation"),
            new IntegrationAuthorization(fx.Options("message-restore-auth"), null), new NoopStorage());
        await service.BanAsync(data.Owner, data.Community, data.Member, new("test", null), default);
        await Assert.ThrowsAsync<BusinessRuleException>(() => service.RestoreRoomMessageAsync(data.Owner, data.Community, message.Id, default));
        await service.UnbanAsync(data.Owner, data.Community, data.Member, default);
        await service.RestoreRoomMessageAsync(data.Owner, data.Community, message.Id, default);
        await service.RestoreRoomMessageAsync(data.Owner, data.Community, memberPinnedMessage.Id, default);

        await using var check = fx.Context("message-restore-check");
        Assert.Null(await check.RoomMessages.Where(x => x.Id == message.Id).Select(x => x.QuarantinedAt).SingleAsync());
        Assert.Equal(CommunityMemberStatus.Left, await check.CommunityMembers.Where(x => x.CommunityId == data.Community && x.UserId == data.Member).Select(x => x.Status).SingleAsync());
        Assert.False(await check.RoomMembers.AnyAsync(x => x.RoomId == data.Room && x.UserId == data.Member));
        Assert.NotNull(await check.RoomMessageReactions.Where(x => x.MessageId == message.Id && x.UserId == data.Member).Select(x => x.QuarantinedAt).SingleAsync());
        Assert.Null(await check.RoomMessageReactions.Where(x => x.MessageId == message.Id && x.UserId == data.Owner).Select(x => x.QuarantinedAt).SingleAsync());
        var memberPin = await check.RoomMessagePins.SingleAsync(x => x.MessageId == memberPinnedMessage.Id && x.PinnedById == data.Member);
        Assert.NotNull(memberPin.QuarantinedAt);
        Assert.NotNull(memberPin.RemovedAt);
        var ownerPin = await check.RoomMessagePins.SingleAsync(x => x.MessageId == message.Id && x.PinnedById == data.Owner);
        Assert.Null(ownerPin.QuarantinedAt);
        Assert.Null(ownerPin.RemovedAt);
        var memberDb = fx.Context("message-restore-member-access");
        var memberMessages = new RoomMessageService(memberDb,
            new IntegrationAuthorization(fx.Options("message-restore-member-auth"), null), new RealtimeEventPublisher(memberDb, new NoopCoordinator()), new NoopStorage());
        await Assert.ThrowsAsync<NotFoundException>(() => memberMessages.HistoryAsync(data.Member, data.Room, null, null, 20, default));
    }

    [PostgreSqlFact]
    public async Task BanQuarantinesPostAndCommentReactionsAndUnbanDoesNotRestoreThem()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var post = new Post { AuthorId = data.Owner, CommunityId = data.Community, Content = "reaction target", Visibility = "PUBLIC" };
        var comment = new Comment { AuthorId = data.Owner, Post = post, Content = "comment target" };
        await using (var seed = fx.Context("reaction-quarantine-seed"))
        {
            seed.Posts.Add(post);
            seed.Comments.Add(comment);
            seed.PostReactions.Add(new PostReaction { PostId = post.Id, UserId = data.Member, Type = "LIKE" });
            seed.CommentReactions.Add(new CommentReaction { CommentId = comment.Id, UserId = data.Member, Type = "LOVE" });
            await seed.SaveChangesAsync();
        }

        var moderator = new CommunityBanService(fx.Context("reaction-quarantine-moderation"),
            new IntegrationAuthorization(fx.Options("reaction-quarantine-auth"), null), new NoopStorage());
        await moderator.BanAsync(data.Owner, data.Community, data.Member, new("test", null), default);
        await using (var check = fx.Context("reaction-quarantine-check"))
        {
            Assert.NotNull(await check.PostReactions.Where(x => x.PostId == post.Id && x.UserId == data.Member).Select(x => x.QuarantinedAt).SingleAsync());
            Assert.NotNull(await check.CommentReactions.Where(x => x.CommentId == comment.Id && x.UserId == data.Member).Select(x => x.QuarantinedAt).SingleAsync());
        }

        var postAccessDb = fx.Context("reaction-quarantine-post-access");
        var postAccess = new SocialNetwork.Infrastructure.Identity.PostAccessService(postAccessDb);
        var postResponse = await new PostReactionService(fx.Context("reaction-quarantine-post-read"), postAccess).GetAsync(post.Id, data.Owner, default);
        var commentResponse = await new CommentReactionService(fx.Context("reaction-quarantine-comment-read"), postAccess).GetAsync(comment.Id, data.Owner, default);
        Assert.Equal(0, postResponse.TotalCount);
        Assert.Equal(0, commentResponse.TotalCount);

        await moderator.UnbanAsync(data.Owner, data.Community, data.Member, default);
        await using var afterUnban = fx.Context("reaction-quarantine-after-unban");
        Assert.NotNull(await afterUnban.PostReactions.Where(x => x.PostId == post.Id && x.UserId == data.Member).Select(x => x.QuarantinedAt).SingleAsync());
        Assert.NotNull(await afterUnban.CommentReactions.Where(x => x.CommentId == comment.Id && x.UserId == data.Member).Select(x => x.QuarantinedAt).SingleAsync());
        Assert.Equal(CommunityMemberStatus.Left, await afterUnban.CommunityMembers.Where(x => x.CommunityId == data.Community && x.UserId == data.Member).Select(x => x.Status).SingleAsync());
    }

    [PostgreSqlFact]
    public async Task BanAndUnbanRollbackReleaseLocksAndDoNotRestoreContent()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var msg = new RoomMessage { RoomId = data.Room, SenderId = data.Member, Content = "historical" };
        await using (var seed = fx.Context("seed")) { seed.RoomMessages.Add(msg); await seed.SaveChangesAsync(); }

        // Fail the service's final SaveChanges after Ban's set-based quarantine work.
        var banDb = fx.Context("ban-fail", new ThrowOnSave());
        var banService = new CommunityBanService(banDb, new IntegrationAuthorization(fx.Options("auth"), null), new NoopStorage());
        await Assert.ThrowsAsync<InvalidOperationException>(() => banService.BanAsync(data.Owner, data.Community, data.Member, new("rollback", null), default));
        await using (var check = fx.Context("check"))
        {
            Assert.Null(await check.RoomMessages.Where(x => x.Id == msg.Id).Select(x => x.QuarantinedAt).SingleAsync());
            Assert.Equal(CommunityMemberStatus.Active, await check.CommunityMembers.Where(x => x.UserId == data.Member).Select(x => x.Status).SingleAsync());
            Assert.Empty(await check.CommunityBans.Where(x => x.CommunityId == data.Community).ToListAsync());
        }

        var banDb2 = fx.Context("ban-ok");
        var service = new CommunityBanService(banDb2, new IntegrationAuthorization(fx.Options("auth2"), null), new NoopStorage());
        await service.BanAsync(data.Owner, data.Community, data.Member, new("ok", null), default);
        var unbanDb = fx.Context("unban-fail", new ThrowOnSave());
        var unban = new CommunityBanService(unbanDb, new IntegrationAuthorization(fx.Options("auth3"), null), new NoopStorage());
        await Assert.ThrowsAsync<InvalidOperationException>(() => unban.UnbanAsync(data.Owner, data.Community, data.Member, default));
        await using var final = fx.Context("final");
        Assert.Null(await final.CommunityBans.Where(x => x.UserId == data.Member).Select(x => x.RevokedAt).SingleAsync());
        Assert.NotNull(await final.RoomMessages.Where(x => x.Id == msg.Id).Select(x => x.QuarantinedAt).SingleAsync());
        var unbanRetryDb = fx.Context("unban-retry");
        var unbanRetry = new CommunityBanService(unbanRetryDb, new IntegrationAuthorization(fx.Options("auth-retry"), null), new NoopStorage());
        await unbanRetry.UnbanAsync(data.Owner, data.Community, data.Member, default);
        Assert.NotNull(await final.RoomMessages.Where(x => x.Id == msg.Id).Select(x => x.QuarantinedAt).SingleAsync());
        Assert.Equal(CommunityMemberStatus.Left, await final.CommunityMembers.Where(x => x.CommunityId == data.Community && x.UserId == data.Member).Select(x => x.Status).SingleAsync());
        Assert.Empty(await final.RoomMembers.Where(x => x.RoomId == data.Room && x.UserId == data.Member).ToListAsync());
        var rejectedDb = fx.Context("after-unban");
        var rejected = new RoomMessageService(rejectedDb, new IntegrationAuthorization(fx.Options("after-unban-auth"), null),
            new RealtimeEventPublisher(rejectedDb, new NoopCoordinator()), new NoopStorage());
        await Assert.ThrowsAsync<NotFoundException>(() => rejected.CreateAsync(data.Member, data.Room, new("still not rejoined"), [], default));
        await using (var rejoin = fx.Context("rejoin"))
        {
            var member = await rejoin.CommunityMembers.SingleAsync(x => x.CommunityId == data.Community && x.UserId == data.Member);
            member.Status = CommunityMemberStatus.Active; member.LeftAt = null; await rejoin.SaveChangesAsync();
        }
        var authorizedDb = fx.Context("after-rejoin");
        var authorized = new RoomMessageService(authorizedDb, new IntegrationAuthorization(fx.Options("after-rejoin-auth"), null),
            new RealtimeEventPublisher(authorizedDb, new NoopCoordinator()), new NoopStorage());
        await authorized.CreateAsync(data.Member, data.Room, new("rejoined independently"), [], default);
    }

    [PostgreSqlFact]
    public async Task UnbanWaitsForTheCommunityLockAndDoesNotRejoinOrRestoreContent()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var original = new RoomMessage { RoomId = data.Room, SenderId = data.Member, Content = "kept quarantined" };
        await using (var seed = fx.Context("seed")) { seed.RoomMessages.Add(original); await seed.SaveChangesAsync(); }
        await new CommunityBanService(fx.Context("ban"), new IntegrationAuthorization(fx.Options("ban-auth"), null), new NoopStorage())
            .BanAsync(data.Owner, data.Community, data.Member, new("test", null), default);

        await using var holder = fx.Context("unban-lock-holder");
        await using var holderTx = await holder.Database.BeginTransactionAsync();
        await holder.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM \"Communities\" WHERE \"Id\" = {data.Community} FOR UPDATE").SingleAsync();
        var unbanDb = fx.Context("unban-op");
        var unban = new CommunityBanService(unbanDb, new IntegrationAuthorization(fx.Options("unban-auth"), null), new NoopStorage());
        var unbanTask = unban.UnbanAsync(data.Owner, data.Community, data.Member, default);
        await fx.WaitUntilBlockedAsync(fx.AppName("unban-op"), unbanTask, "Unban blocked behind Community lock");
        await holderTx.CommitAsync();
        await unbanTask;

        await using var check = fx.Context("unban-check");
        Assert.Equal(CommunityMemberStatus.Left, await check.CommunityMembers.Where(x => x.CommunityId == data.Community && x.UserId == data.Member).Select(x => x.Status).SingleAsync());
        Assert.NotNull(await check.RoomMessages.Where(x => x.Id == original.Id).Select(x => x.QuarantinedAt).SingleAsync());
        Assert.True(await check.Rooms.AnyAsync(x => x.Id == data.Room));
        var createDb = fx.Context("unban-create");
        var create = new RoomMessageService(createDb, new IntegrationAuthorization(fx.Options("unban-create-auth"), null),
            new RealtimeEventPublisher(createDb, new NoopCoordinator()), new NoopStorage());
        await Assert.ThrowsAsync<NotFoundException>(() => create.CreateAsync(data.Member, data.Room, new("still left"), [], default));
    }

    [PostgreSqlFact]
    public async Task FailedMessageTransactionRollsBackMessageAndOutboxAndReleasesLock()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var failingDb = fx.Context("message-fail", new ThrowOnSecondSave());
        var failing = new RoomMessageService(failingDb, new IntegrationAuthorization(fx.Options("message-auth-fail"), null),
            new RealtimeEventPublisher(failingDb, new NoopCoordinator()), new NoopStorage());
        await Assert.ThrowsAsync<InvalidOperationException>(() => failing.CreateAsync(data.Member, data.Room, new("rollback me"), [], default));
        await using (var check = fx.Context("check-message-rollback"))
        {
            Assert.Empty(await check.RoomMessages.Where(x => x.RoomId == data.Room).ToListAsync());
            Assert.Empty(await check.RealtimeOutboxMessages.Where(x => x.PayloadJson.Contains(data.Room.ToString())).ToListAsync());
        }
        var retryDb = fx.Context("message-after-rollback");
        var retry = new RoomMessageService(retryDb, new IntegrationAuthorization(fx.Options("message-auth-retry"), null),
            new RealtimeEventPublisher(retryDb, new NoopCoordinator()), new NoopStorage());
        await retry.CreateAsync(data.Member, data.Room, new("after rollback"), [], default);
    }

    [PostgreSqlFact]
    public async Task OutboxDispatchSuppressesQueuedMessageAfterBanAndUnban()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        await using (var clear = fx.Context("outbox-reset"))
            await clear.RealtimeOutboxMessages.ExecuteUpdateAsync(x => x.SetProperty(row => row.DispatchedAtUtc, DateTime.UtcNow));
        var message = new RoomMessage { RoomId = data.Room, SenderId = data.Member, Content = "private after ban" };
        await using (var db = fx.Context("seed")) { db.RoomMessages.Add(message); await db.SaveChangesAsync(); }
        var evt = new RealtimeEvent(Guid.NewGuid(), "MessageCreated", 1, DateTime.UtcNow, null, "ROOM", data.Room.ToString(),
            new Dictionary<string, object?> { ["id"] = message.Id, ["actorId"] = data.Member, ["content"] = message.Content });
        await using (var db = fx.Context("outbox-seed"))
        {
            db.RealtimeOutboxMessages.Add(new() { Id = evt.EventId, EventType = evt.EventType, Version = evt.Version,
                PayloadJson = JsonSerializer.Serialize(evt, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
                RecipientUserIdsJson = JsonSerializer.Serialize(new[] { data.Owner, data.Member }), CreatedAtUtc = evt.OccurredAtUtc });
            await db.SaveChangesAsync();
        }
        var banDb = fx.Context("ban");
        await new CommunityBanService(banDb, new IntegrationAuthorization(fx.Options("auth"), null), new NoopStorage())
            .BanAsync(data.Owner, data.Community, data.Member, new("test", null), default);
        var coordinator = new RecordingCoordinator();
        var services = new ServiceCollection();
        services.AddScoped(_ => fx.Context("dispatcher"));
        services.AddScoped<IRealtimeSubscriptionAuthorization>(sp => new RealtimeSubscriptionAuthorization(sp.GetRequiredService<AppDbContext>()));
        services.AddSingleton<IRealtimeCoordinator>(coordinator);
        await using var provider = services.BuildServiceProvider();
        var dispatcher = new RealtimeOutboxDispatcher(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<RealtimeOutboxDispatcher>.Instance);
        var dispatch = typeof(RealtimeOutboxDispatcher).GetMethod("DispatchBatchAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (Task)dispatch.Invoke(dispatcher, [CancellationToken.None])!;
        Assert.Equal(0, coordinator.Deliveries);
        await new CommunityBanService(fx.Context("unban"), new IntegrationAuthorization(fx.Options("auth-unban"), null), new NoopStorage())
            .UnbanAsync(data.Owner, data.Community, data.Member, default);
        await (Task)dispatch.Invoke(dispatcher, [CancellationToken.None])!;
        Assert.Equal(0, coordinator.Deliveries);
        await using var check = fx.Context("check");
        Assert.NotNull(await check.RealtimeOutboxMessages.Where(x => x.Id == evt.EventId).Select(x => x.DispatchedAtUtc).SingleAsync());
        Assert.NotNull(await check.RoomMessages.Where(x => x.Id == message.Id).Select(x => x.QuarantinedAt).SingleAsync());
    }

    [PostgreSqlFact]
    public async Task OutboxDispatchRechecksCurrentRoomAccessAndBlockState()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        await using (var reset = fx.Context("outbox-access-reset"))
        {
            await reset.RealtimeOutboxMessages.ExecuteUpdateAsync(x => x.SetProperty(row => row.DispatchedAtUtc, DateTime.UtcNow));
            await reset.Rooms.Where(x => x.Id == data.Room).ExecuteUpdateAsync(x => x.SetProperty(row => row.IsPublic, false));
            reset.RoomMembers.Add(new RoomMember { RoomId = data.Room, UserId = data.Member });
            await reset.SaveChangesAsync();
        }
        var accessMessage = new RoomMessage { RoomId = data.Room, SenderId = data.Owner, Content = "queued for room member" };
        var blockedMessage = new RoomMessage { RoomId = data.Room, SenderId = data.Member, Content = "queued before block" };
        var accessEvent = new RealtimeEvent(Guid.NewGuid(), "MessageCreated", 1, DateTime.UtcNow, null, "ROOM", data.Room.ToString(),
            new Dictionary<string, object?> { ["id"] = accessMessage.Id, ["actorId"] = data.Owner, ["content"] = accessMessage.Content });
        var blockedEvent = new RealtimeEvent(Guid.NewGuid(), "MessageCreated", 1, DateTime.UtcNow, null, "ROOM", data.Room.ToString(),
            new Dictionary<string, object?> { ["id"] = blockedMessage.Id, ["actorId"] = data.Member, ["content"] = blockedMessage.Content });
        await using (var seed = fx.Context("outbox-access-seed"))
        {
            seed.RoomMessages.AddRange(accessMessage, blockedMessage);
            seed.RealtimeOutboxMessages.AddRange(
                ToOutbox(accessEvent, [data.Member]),
                ToOutbox(blockedEvent, [data.Owner]));
            await seed.SaveChangesAsync();
        }
        await using (var changeAccess = fx.Context("outbox-access-change"))
        {
            await changeAccess.RoomMembers.Where(x => x.RoomId == data.Room && x.UserId == data.Member).ExecuteDeleteAsync();
            changeAccess.UserBlocks.Add(new UserBlock { BlockerId = data.Member, BlockedId = data.Owner });
            await changeAccess.SaveChangesAsync();
        }

        var coordinator = new RecordingCoordinator();
        var services = new ServiceCollection();
        services.AddScoped(_ => fx.Context("outbox-access-dispatcher"));
        services.AddScoped<IRealtimeSubscriptionAuthorization>(sp => new RealtimeSubscriptionAuthorization(sp.GetRequiredService<AppDbContext>()));
        services.AddSingleton<IRealtimeCoordinator>(coordinator);
        await using var provider = services.BuildServiceProvider();
        var dispatcher = new RealtimeOutboxDispatcher(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<RealtimeOutboxDispatcher>.Instance);
        var dispatch = typeof(RealtimeOutboxDispatcher).GetMethod("DispatchBatchAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (Task)dispatch.Invoke(dispatcher, [CancellationToken.None])!;

        Assert.Equal(0, coordinator.Deliveries);
        await using var check = fx.Context("outbox-access-check");
        foreach (var eventId in new[] { accessEvent.EventId, blockedEvent.EventId })
            Assert.NotNull(await check.RealtimeOutboxMessages.Where(x => x.Id == eventId).Select(x => x.DispatchedAtUtc).SingleAsync());
    }

    private static RealtimeOutboxMessage ToOutbox(RealtimeEvent evt, IReadOnlyCollection<Guid> recipients) => new()
    {
        Id = evt.EventId,
        EventType = evt.EventType,
        Version = evt.Version,
        PayloadJson = JsonSerializer.Serialize(evt, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
        RecipientUserIdsJson = JsonSerializer.Serialize(recipients, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
        CreatedAtUtc = evt.OccurredAtUtc
    };

    [PostgreSqlFact]
    public async Task OutboxRetryCanRedeliverButKeepsTheSameEventId()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        await using (var clear = fx.Context("retry-reset"))
            await clear.RealtimeOutboxMessages.ExecuteUpdateAsync(x => x.SetProperty(row => row.DispatchedAtUtc, DateTime.UtcNow));
        var message = new RoomMessage { RoomId = data.Room, SenderId = data.Member, Content = "retry-safe" };
        await using (var seed = fx.Context("retry-message")) { seed.RoomMessages.Add(message); await seed.SaveChangesAsync(); }
        var evt = new RealtimeEvent(Guid.NewGuid(), "MessageCreated", 1, DateTime.UtcNow, null, "ROOM", data.Room.ToString(),
            new Dictionary<string, object?> { ["id"] = message.Id, ["actorId"] = data.Member, ["content"] = message.Content });
        await using (var seed = fx.Context("retry-outbox"))
        {
            seed.RealtimeOutboxMessages.Add(new() { Id = evt.EventId, EventType = evt.EventType, Version = evt.Version,
                PayloadJson = JsonSerializer.Serialize(evt, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
                RecipientUserIdsJson = JsonSerializer.Serialize(new[] { data.Owner }), CreatedAtUtc = evt.OccurredAtUtc });
            await seed.SaveChangesAsync();
        }
        var coordinator = new FailOnceCoordinator();
        await using var baseline = fx.Context("retry-baseline");
        var notificationsBefore = await baseline.Notifications.CountAsync();
        var services = new ServiceCollection();
        services.AddScoped(_ => fx.Context("retry-dispatcher"));
        services.AddScoped<IRealtimeSubscriptionAuthorization>(sp => new RealtimeSubscriptionAuthorization(sp.GetRequiredService<AppDbContext>()));
        services.AddSingleton<IRealtimeCoordinator>(coordinator);
        await using var provider = services.BuildServiceProvider();
        var dispatcher = new RealtimeOutboxDispatcher(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<RealtimeOutboxDispatcher>.Instance);
        var dispatch = typeof(RealtimeOutboxDispatcher).GetMethod("DispatchBatchAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (Task)dispatch.Invoke(dispatcher, [CancellationToken.None])!;
        Assert.Single(coordinator.EventIds);
        await using (var retry = fx.Context("retry-release"))
            await retry.RealtimeOutboxMessages.Where(x => x.Id == evt.EventId)
                .ExecuteUpdateAsync(x => x.SetProperty(row => row.NextAttemptAtUtc, (DateTime?)null));
        await (Task)dispatch.Invoke(dispatcher, [CancellationToken.None])!;
        Assert.Equal(2, coordinator.EventIds.Count);
        Assert.All(coordinator.EventIds, id => Assert.Equal(evt.EventId, id));
        Assert.Equal(2, coordinator.Payloads.Count);
        Assert.Equal(coordinator.Payloads[0], coordinator.Payloads[1]);
        Assert.Equal(JsonSerializer.Serialize(evt, new JsonSerializerOptions(JsonSerializerDefaults.Web)), coordinator.Payloads[0]);
        await using var check = fx.Context("retry-check");
        Assert.Equal(1, await check.RoomMessages.CountAsync(x => x.Id == message.Id));
        Assert.Equal(1, await check.RealtimeOutboxMessages.CountAsync(x => x.Id == evt.EventId));
        Assert.Equal(1, await check.RealtimeOutboxMessages.Where(x => x.Id == evt.EventId).Select(x => x.Attempts).SingleAsync());
        Assert.Equal(notificationsBefore, await check.Notifications.CountAsync());
    }

    [PostgreSqlFact]
    public async Task OutboxConcurrentWorkersRespectCommittedLeaseAndSkipLockedRows()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        await using (var reset = fx.Context("worker-reset"))
            await reset.RealtimeOutboxMessages.ExecuteUpdateAsync(x => x.SetProperty(row => row.DispatchedAtUtc, DateTime.UtcNow));

        var evt = new RealtimeEvent(Guid.NewGuid(), "AuditEvent", 1, DateTime.UtcNow, null,
            "COMMUNITY", Guid.NewGuid().ToString(), new Dictionary<string, object?>());
        await using (var seed = fx.Context("worker-seed"))
        {
            seed.RealtimeOutboxMessages.Add(ToOutbox(evt, [Guid.NewGuid()]));
            await seed.SaveChangesAsync();
        }

        var coordinator = new BlockingCoordinator();
        var contextNumber = 0;
        var services = new ServiceCollection();
        services.AddScoped<AppDbContext>(_ => fx.Context($"worker-{Interlocked.Increment(ref contextNumber)}"));
        services.AddScoped<IRealtimeSubscriptionAuthorization>(sp => new RealtimeSubscriptionAuthorization(sp.GetRequiredService<AppDbContext>()));
        services.AddSingleton<IRealtimeCoordinator>(coordinator);
        await using var provider = services.BuildServiceProvider();
        var dispatcher = new RealtimeOutboxDispatcher(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<RealtimeOutboxDispatcher>.Instance);
        var dispatch = typeof(RealtimeOutboxDispatcher).GetMethod("DispatchBatchAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;

        var firstWorker = (Task)dispatch.Invoke(dispatcher, [CancellationToken.None])!;
        await coordinator.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await (Task)dispatch.Invoke(dispatcher, [CancellationToken.None])!;

        Assert.Equal(1, coordinator.Deliveries);
        await using (var leased = fx.Context("worker-lease-check"))
        {
            var row = await leased.RealtimeOutboxMessages.SingleAsync(x => x.Id == evt.EventId);
            Assert.Null(row.DispatchedAtUtc);
            Assert.True(row.ProcessingUntilUtc > DateTime.UtcNow);
        }

        coordinator.Release.TrySetResult();
        await firstWorker;
        await using var check = fx.Context("worker-complete-check");
        var completed = await check.RealtimeOutboxMessages.SingleAsync(x => x.Id == evt.EventId);
        Assert.NotNull(completed.DispatchedAtUtc);
        Assert.Null(completed.ProcessingUntilUtc);
        Assert.Equal(1, coordinator.Deliveries);
    }

    [PostgreSqlFact]
    public async Task OutboxExpiredLeaseCanBeClaimedAndCompleted()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        await using (var reset = fx.Context("lease-expiry-reset"))
            await reset.RealtimeOutboxMessages.ExecuteUpdateAsync(x => x.SetProperty(row => row.DispatchedAtUtc, DateTime.UtcNow));

        var evt = new RealtimeEvent(Guid.NewGuid(), "AuditEvent", 1, DateTime.UtcNow, null,
            "COMMUNITY", Guid.NewGuid().ToString(), new Dictionary<string, object?>());
        var row = ToOutbox(evt, [Guid.NewGuid()]);
        row.ProcessingUntilUtc = DateTime.UtcNow.AddMinutes(-1);
        await using (var seed = fx.Context("lease-expiry-seed"))
        {
            seed.RealtimeOutboxMessages.Add(row);
            await seed.SaveChangesAsync();
        }

        var coordinator = new RecordingCoordinator();
        var services = new ServiceCollection();
        services.AddScoped(_ => fx.Context("lease-expiry-worker"));
        services.AddScoped<IRealtimeSubscriptionAuthorization>(sp => new RealtimeSubscriptionAuthorization(sp.GetRequiredService<AppDbContext>()));
        services.AddSingleton<IRealtimeCoordinator>(coordinator);
        await using var provider = services.BuildServiceProvider();
        var dispatcher = new RealtimeOutboxDispatcher(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<RealtimeOutboxDispatcher>.Instance);
        var dispatch = typeof(RealtimeOutboxDispatcher).GetMethod("DispatchBatchAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;

        await (Task)dispatch.Invoke(dispatcher, [CancellationToken.None])!;

        Assert.Equal(1, coordinator.Deliveries);
        await using var check = fx.Context("lease-expiry-check");
        var completed = await check.RealtimeOutboxMessages.SingleAsync(x => x.Id == evt.EventId);
        Assert.NotNull(completed.DispatchedAtUtc);
        Assert.Null(completed.ProcessingUntilUtc);
    }

    [PostgreSqlFact]
    public async Task BanSerializesAgainstCommunityMembershipReactivation()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        var defaultRole = new CommunityRole
        {
            CommunityId = data.Community,
            Name = "member-rejoin-default",
            Position = 0,
            IsDefault = true
        };
        await using (var setup = fx.Context("member-rejoin-seed"))
        {
            setup.CommunityRoles.Add(defaultRole);
            setup.CommunityMemberRoles.Add(new CommunityMemberRole
            {
                CommunityId = data.Community,
                UserId = data.Member,
                RoleId = defaultRole.Id
            });
            await setup.SaveChangesAsync();
        }
        var memberDb = fx.Context("member-rejoin-op");
        var banGate = new Gate();
        var banTask = new CommunityBanService(fx.Context("member-rejoin-ban"),
            new IntegrationAuthorization(fx.Options("member-rejoin-ban-auth"), banGate), new NoopStorage())
            .BanAsync(data.Owner, data.Community, data.Member, new("test", null), default);
        await WaitForGateAsync(banGate, banTask);
        Assert.True(await fx.IsCommunityRowLockedAsync(data.Community),
            $"Ban's post-lock barrier fired, but PostgreSQL allowed NOWAIT on Communities.Id={data.Community}.");

        var rejoinAuth = new IntegrationAuthorization(fx.Options("member-rejoin-auth"), null);
        var rejoinTask = new CommunityMemberService(
            new CommunityRepository(memberDb),
            new CommunityMemberRepository(memberDb, rejoinAuth),
            rejoinAuth)
            .UpdateStatusAsync(data.Owner, data.Community, data.Member,
                new UpdateCommunityMemberStatusRequest { Status = CommunityMemberStatus.Active });
        await fx.WaitUntilBlockedAsync(fx.AppName("member-rejoin-op"), rejoinTask,
            "membership reactivation blocked behind Ban", default, banTask, banGate);
        banGate.Release.TrySetResult();
        await banTask;
        await Assert.ThrowsAsync<ForbiddenException>(() => rejoinTask);

        await using var check = fx.Context("member-rejoin-check");
        Assert.Equal(CommunityMemberStatus.Left, await check.CommunityMembers.Where(x => x.CommunityId == data.Community && x.UserId == data.Member).Select(x => x.Status).SingleAsync());
        Assert.True(await check.CommunityBans.AnyAsync(x => x.CommunityId == data.Community && x.UserId == data.Member
            && x.RevokedAt == null && (x.ExpiresAt == null || x.ExpiresAt > DateTime.UtcNow)));
        Assert.Empty(await check.CommunityMemberRoles.Where(x => x.CommunityId == data.Community && x.UserId == data.Member).ToArrayAsync());
    }

    [PostgreSqlFact]
    public async Task BanSerializesAgainstPrivateRoomGrantCreation()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var data = await fx.SeedAsync();
        await using (var setup = fx.Context("grant-setup"))
        {
            var room = await setup.Rooms.SingleAsync(x => x.Id == data.Room);
            room.IsPublic = false;
            await setup.SaveChangesAsync();
        }
        var banGate = new Gate();
        var banTask = new CommunityBanService(fx.Context("grant-ban-op"),
            new IntegrationAuthorization(fx.Options("grant-ban-auth"), banGate), new NoopStorage())
            .BanAsync(data.Owner, data.Community, data.Member, new("test", null), default);
        await WaitForGateAsync(banGate, banTask);

        var grantDb = fx.Context("grant-create-op");
        var publisher = new RealtimeEventPublisher(grantDb, new NoopCoordinator());
        var grantTask = new RoomMemberRepository(grantDb, publisher, new IntegrationAuthorization(fx.Options("grant-create-auth"), null)).AddAsync(new RoomMember
        {
            RoomId = data.Room,
            UserId = data.Member,
            JoinedAt = DateTime.UtcNow
        }, data.Owner);
        await fx.WaitUntilBlockedAsync(fx.AppName("grant-create-op"), grantTask,
            "private Room grant blocked behind Ban", default, banTask, banGate);
        banGate.Release.TrySetResult();
        await banTask;
        await Assert.ThrowsAsync<ForbiddenException>(() => grantTask);

        await using var check = fx.Context("grant-create-check");
        Assert.False(await check.RoomMembers.AnyAsync(x => x.RoomId == data.Room && x.UserId == data.Member));
    }

    private sealed class Gate
    {
        private int _calls;
        public TaskCompletionSource Locked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task PauseOnSecondAsync()
        {
            if (Interlocked.Increment(ref _calls) != 2) return;
            await PauseAsync();
        }
        public async Task PauseAsync()
        {
            Locked.TrySetResult();
            await Release.Task.WaitAsync(TimeSpan.FromSeconds(15));
        }
    }

    private static async Task WaitForGateAsync(Gate gate, Task operation)
    {
        if (await Task.WhenAny(gate.Locked.Task, operation) == operation)
        {
            await operation;
            throw new InvalidOperationException("Operation completed before reaching its post-lock barrier.");
        }
        await gate.Locked.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private static RoomMessageService MessageService(AppDbContext db, DbContextOptions<AppDbContext> authorizationOptions, bool grantMessageSend = true) =>
        new(db, new IntegrationAuthorization(authorizationOptions, null, grantMessageSend: grantMessageSend),
            new RealtimeEventPublisher(db, new NoopCoordinator()), new NoopStorage());

    private sealed class IntegrationAuthorization(DbContextOptions<AppDbContext> options, Gate? gate, bool gateOnAccess = false, bool gateOnFirstPermission = false, bool gateOnFirstAccess = false, bool gateOnSecondRoomAccess = false, bool grantMessageSend = true) : ICommunityAuthorization
    {
        private int _accessCalls;
        private int _permissionCalls;
        private int _roomAccessCalls;
        public async Task<CommunityAccess> GetAccessAsync(Guid communityId, Guid userId, CancellationToken cancellationToken = default)
        {
            await using var db = new AppDbContext(options);
            var member = await db.CommunityMembers.AnyAsync(x => x.CommunityId == communityId && x.UserId == userId && x.Status == CommunityMemberStatus.Active, cancellationToken);
            var banned = await db.CommunityBans.AnyAsync(x => x.CommunityId == communityId && x.UserId == userId && x.RevokedAt == null && (x.ExpiresAt == null || x.ExpiresAt > DateTime.UtcNow), cancellationToken);
            var owner = await db.Communities.AnyAsync(x => x.Id == communityId && x.OwnerId == userId, cancellationToken);
            var result = new CommunityAccess { IsOwner = owner, IsMember = owner || member && !banned, HasMembership = owner || member && !banned,
                IsBanned = banned, Permissions = owner || member && !banned ? CommunityPermissions.All : [] };
            var accessCall = Interlocked.Increment(ref _accessCalls);
            if (gate is not null && (gateOnFirstAccess && accessCall == 1 || gateOnAccess && accessCall == 2)) await gate.PauseAsync();
            return result;
        }
        public async Task<CommunityAccess> RequireCommunityPermissionAsync(Guid communityId, Guid userId, string permission, CancellationToken cancellationToken = default)
        {
            var access = await GetAccessAsync(communityId, userId, cancellationToken);
            if (!access.Permissions.Contains(permission)) throw new ForbiddenException("Permission denied.");
            if (gate is not null)
            {
                if (gateOnFirstPermission && Interlocked.Increment(ref _permissionCalls) == 1) await gate.PauseAsync();
                else await gate.PauseOnSecondAsync();
            }
            return access;
        }
        public async Task<RoomAccess> GetRoomAccessAsync(Guid roomId, Guid userId, CancellationToken cancellationToken = default)
        {
            await using var db = new AppDbContext(options);
            var room = await db.Rooms.Where(x => x.Id == roomId).Select(x => new { x.CommunityId, x.IsPublic }).SingleOrDefaultAsync(cancellationToken);
            if (room is null) return new();
            var community = room.CommunityId;
            var access = await GetAccessAsync(community, userId, cancellationToken);
            await using var grantDb = new AppDbContext(options);
            var hasGrant = await grantDb.RoomMembers.AnyAsync(x => x.RoomId == roomId && x.UserId == userId, cancellationToken);
            var canView = access.IsOwner || access.IsMember && (room.IsPublic || hasGrant);
            var permissions = canView
                ? new List<string> { CommunityPermissions.MessageDeleteOwn, CommunityPermissions.CommunityMemberManage, CommunityPermissions.MessagePin }
                : [];
            if (canView && grantMessageSend) permissions.Add(CommunityPermissions.MessageSend);
            var result = new RoomAccess { CanView = canView, IsRoomMember = access.IsMember && canView, Permissions = permissions };
            if (gate is not null && gateOnSecondRoomAccess && Interlocked.Increment(ref _roomAccessCalls) == 2)
                await gate.PauseAsync();
            return result;
        }
        public async Task<RoomAccess> RequireRoomPermissionAsync(Guid roomId, Guid userId, string permission, CancellationToken cancellationToken = default)
        {
            var access = await GetRoomAccessAsync(roomId, userId, cancellationToken);
            if (!access.Permissions.Contains(permission)) throw new ForbiddenException("Permission denied.");
            if (gate is not null) await gate.PauseOnSecondAsync();
            return access;
        }
        public Task<IReadOnlyDictionary<Guid, RoomAccess>> GetRoomAccessesAsync(Guid communityId, Guid userId, IReadOnlyCollection<Guid> roomIds, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<Guid, RoomAccess>>(new Dictionary<Guid, RoomAccess>());
    }

    private sealed class GatedPostAccess(SocialNetwork.Application.Content.Posts.Interfaces.IPostAccessService inner, Gate? gate, bool pauseOnFirstCall = false) : SocialNetwork.Application.Content.Posts.Interfaces.IPostAccessService
    {
        private int _calls;
        public async Task EnsureCanViewAsync(Guid postId, Guid? viewerId, CancellationToken ct)
        {
            await inner.EnsureCanViewAsync(postId, viewerId, ct);
            var call = Interlocked.Increment(ref _calls);
            if (gate is not null && (pauseOnFirstCall ? call == 1 : call == 2)) await gate.PauseAsync();
        }
    }

    private sealed class ThrowOnSave : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            ValueTask.FromException<InterceptionResult<int>>(new InvalidOperationException("Injected transactional failure."));
    }

    private sealed class ThrowOnSecondSave : SaveChangesInterceptor
    {
        private int _calls;
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            Interlocked.Increment(ref _calls) == 2
                ? ValueTask.FromException<InterceptionResult<int>>(new InvalidOperationException("Injected transactional failure."))
                : ValueTask.FromResult(result);
    }

    private sealed class NoopCoordinator : IRealtimeCoordinator { public Task<(int RecipientCount, int ConnectionCount)> DeliverAsync(RealtimeDelivery delivery, CancellationToken cancellationToken = default) => Task.FromResult((0, 0)); }
    private sealed class RecordingCoordinator : IRealtimeCoordinator
    {
        public int Deliveries { get; private set; }
        public Task<(int RecipientCount, int ConnectionCount)> DeliverAsync(RealtimeDelivery delivery, CancellationToken cancellationToken = default) { Deliveries++; return Task.FromResult((1, 0)); }
    }
    private sealed class BlockingCoordinator : IRealtimeCoordinator
    {
        private int _deliveries;
        public int Deliveries => Volatile.Read(ref _deliveries);
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<(int RecipientCount, int ConnectionCount)> DeliverAsync(RealtimeDelivery delivery, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _deliveries);
            Entered.TrySetResult();
            await Release.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
            return (1, 0);
        }
    }
    private sealed class FailOnceCoordinator : IRealtimeCoordinator
    {
        public List<Guid> EventIds { get; } = [];
        public List<string> Payloads { get; } = [];
        public Task<(int RecipientCount, int ConnectionCount)> DeliverAsync(RealtimeDelivery delivery, CancellationToken cancellationToken = default)
        {
            EventIds.Add(delivery.Event.EventId);
            Payloads.Add(JsonSerializer.Serialize(delivery.Event, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
            if (EventIds.Count == 1) throw new InvalidOperationException("Simulated worker loss after delivery.");
            return Task.FromResult((1, 0));
        }
    }
    private sealed class NoopStorage : IStorageService
    {
        public Task<StoredFile> UploadAsync(FileUploadRequest file, string category, CancellationToken cancellationToken = default) => Task.FromResult(new StoredFile("unused"));
        public Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> ExistsAsync(string storageKey, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<StorageObjectMetadata?> GetMetadataAsync(string storageKey, CancellationToken cancellationToken = default) => Task.FromResult<StorageObjectMetadata?>(null);
        public Task<SignedStorageUrl> CreateSignedUrlAsync(string storageKey, Uri requestBaseUri, CancellationToken cancellationToken = default) => Task.FromResult(new SignedStorageUrl("/", DateTime.UtcNow.AddMinutes(1)));
        public Task<Stream> OpenSignedReadAsync(string storageKey, long expiresAt, string signature, CancellationToken cancellationToken = default) => Task.FromResult<Stream>(Stream.Null);
    }

    private sealed class Fixture(string connection) : IAsyncDisposable
    {
        private static readonly SemaphoreSlim MigrationLock = new(1, 1);
        private readonly string _tag = Guid.NewGuid().ToString("N");
        private readonly object _resourceLock = new();
        private readonly HashSet<string> _poolConnectionStrings = new(StringComparer.Ordinal);
        private readonly List<AppDbContext> _contexts = [];
        public string AppName(string name) => $"{name}-{_tag}";
        private string ConnectionFor(string name)
        {
            var connectionString = new NpgsqlConnectionStringBuilder(connection)
                { ApplicationName = AppName(name), Pooling = true, MaxPoolSize = 2 }.ConnectionString;
            lock (_resourceLock) _poolConnectionStrings.Add(connectionString);
            return connectionString;
        }
        public DbContextOptions<AppDbContext> Options(string name) => new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(ConnectionFor(name)).Options;
        public AppDbContext Context(string name, IInterceptor? interceptor = null)
        {
            var builder = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(ConnectionFor(name));
            if (interceptor is not null) builder.AddInterceptors(interceptor);
            var context = new AppDbContext(builder.Options);
            lock (_resourceLock) _contexts.Add(context);
            return context;
        }
        public async ValueTask DisposeAsync()
        {
            AppDbContext[] contexts;
            string[] pools;
            lock (_resourceLock) { contexts = _contexts.ToArray(); pools = _poolConnectionStrings.ToArray(); }
            foreach (var context in contexts) await context.DisposeAsync();
            foreach (var pool in pools)
            {
                await using var connectionToClear = new NpgsqlConnection(pool);
                NpgsqlConnection.ClearPool(connectionToClear);
            }
        }
        public static async Task<Fixture> CreateAsync(string connection)
        {
            var builder = new NpgsqlConnectionStringBuilder(connection);
            if (builder.Database != "social_network_m4_test" || builder.Port != 55432)
                throw new InvalidOperationException("M4 integration tests only allow the dedicated disposable social_network_m4_test database on port 55432.");
            var fx = new Fixture(connection);
            await MigrationLock.WaitAsync();
            try { await using var db = fx.Context("migrations"); await db.Database.MigrateAsync(); }
            finally { MigrationLock.Release(); }
            return fx;
        }
        public async Task<(Guid Owner, Guid Member, Guid Community, Guid Room)> SeedAsync()
        {
            var owner = new User { Email = $"{Guid.NewGuid():N}@test.invalid", Username = $"owner{Guid.NewGuid():N}"[..20], PasswordHash = "x" };
            var member = new User { Email = $"{Guid.NewGuid():N}@test.invalid", Username = $"member{Guid.NewGuid():N}"[..20], PasswordHash = "x" };
            var community = new Community { OwnerId = owner.Id, Name = "test", Slug = Guid.NewGuid().ToString("N") };
            var room = new Room { CommunityId = community.Id, Name = "general" };
            await using var db = Context("seed");
            db.Users.AddRange(owner, member); db.Communities.Add(community);
            db.CommunityMembers.Add(new CommunityMember { CommunityId = community.Id, UserId = member.Id, Status = CommunityMemberStatus.Active });
            db.Rooms.Add(room); await db.SaveChangesAsync();
            return (owner.Id, member.Id, community.Id, room.Id);
        }
        public async Task WaitUntilBlockedAsync(string applicationName, Task participant, string phase, CancellationToken cancellationToken = default)
        {
            await WaitUntilBlockedCoreAsync(applicationName, participant, phase, cancellationToken);
        }

        public async Task WaitUntilBlockedAsync(string applicationName, Task participant, string phase, CancellationToken cancellationToken, Task cleanupParticipant, params Gate[] gatesToReleaseOnFailure)
        {
            try { await WaitUntilBlockedCoreAsync(applicationName, participant, phase, cancellationToken); }
            catch
            {
                foreach (var gate in gatesToReleaseOnFailure) gate.Release.TrySetResult();
                await DrainParticipantAsync(participant);
                await DrainParticipantAsync(cleanupParticipant);
                throw;
            }
        }

        public async Task<bool> IsCommunityRowLockedAsync(Guid communityId)
        {
            await using var conn = new NpgsqlConnection(connection);
            await conn.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await using var cmd = new NpgsqlCommand("SELECT \"Id\" FROM \"Communities\" WHERE \"Id\" = @communityId FOR UPDATE NOWAIT", conn, tx);
            cmd.Parameters.AddWithValue("communityId", communityId);
            try
            {
                await cmd.ExecuteScalarAsync();
                return false;
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.LockNotAvailable)
            {
                return true;
            }
        }

        public async Task WaitUntilBlockedAsync(string applicationName, Task participant, string phase, CancellationToken cancellationToken, params Gate[] gatesToReleaseOnFailure)
        {
            try { await WaitUntilBlockedCoreAsync(applicationName, participant, phase, cancellationToken); }
            catch
            {
                foreach (var gate in gatesToReleaseOnFailure) gate.Release.TrySetResult();
                await DrainParticipantAsync(participant);
                throw;
            }
        }

        private static async Task DrainParticipantAsync(Task participant)
        {
            try { await participant.WaitAsync(TimeSpan.FromSeconds(10)); }
            catch { /* Preserve the original phase failure after giving the transaction owner time to unwind. */ }
        }

        private async Task WaitUntilBlockedCoreAsync(string applicationName, Task participant, string phase, CancellationToken cancellationToken)
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            await using var diagnosticConnection = new NpgsqlConnection(connection);
            await diagnosticConnection.OpenAsync(cancellationToken);
            while (DateTime.UtcNow < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (participant.IsCompleted)
                {
                    _lastActivity = await ReadPostgresDiagnosticsAsync(diagnosticConnection, applicationName, cancellationToken);
                    try { await participant; }
                    catch (Exception ex) { throw new InvalidOperationException($"{phase}: participant '{applicationName}' failed before PostgreSQL reported its lock wait. PostgreSQL: {_lastActivity}", ex); }
                    throw new InvalidOperationException($"{phase}: participant '{applicationName}' completed before PostgreSQL reported its lock wait. PostgreSQL: {_lastActivity}");
                }
                _lastActivity = await ReadPostgresDiagnosticsAsync(diagnosticConnection, applicationName, cancellationToken);
                if (_lastActivity.StartsWith("BLOCKED:", StringComparison.Ordinal)) return;
                await Task.Delay(20, cancellationToken);
            }
            if (participant.IsCompleted)
            {
                _lastActivity = await ReadPostgresDiagnosticsAsync(diagnosticConnection, applicationName, cancellationToken);
                try { await participant; }
                catch (Exception ex) { throw new InvalidOperationException($"{phase}: participant '{applicationName}' failed before its lock wait; PostgreSQL: {_lastActivity}.", ex); }
                throw new InvalidOperationException($"{phase}: participant '{applicationName}' completed before its lock wait; PostgreSQL: {_lastActivity}.");
            }
            throw new TimeoutException($"{phase}: PostgreSQL did not report '{applicationName}' waiting on a lock within 10 seconds; PostgreSQL: {_lastActivity}.");
        }

        private static async Task<string> ReadPostgresDiagnosticsAsync(NpgsqlConnection conn, string expectedWaiter, CancellationToken ct)
        {
            const string sql = """
                SELECT CASE WHEN EXISTS (SELECT 1 FROM pg_stat_activity w WHERE w.datname = current_database()
                        AND w.application_name = @app AND w.wait_event_type = 'Lock') THEN 'BLOCKED:' ELSE 'NOT BLOCKED:' END
                    || E'\\n' || COALESCE(string_agg(
                    concat(CASE WHEN a.application_name = @app AND a.wait_event_type = 'Lock' THEN 'BLOCKED: ' ELSE '' END,
                        'pid=', a.pid, ' app=', a.application_name, ' state=', a.state,
                        ' wait=', COALESCE(a.wait_event_type, '-'), '/', COALESCE(a.wait_event, '-'),
                        ' xid=', COALESCE(a.backend_xid::text, '-'), ' xact=', COALESCE(a.xact_start::text, '-'),
                        ' blockers=', COALESCE(array_to_string(pg_blocking_pids(a.pid), ','), '-'),
                        ' query=', left(replace(a.query, E'\\n', ' '), 240)), E'\\n' ORDER BY a.application_name),
                'no application sessions')
                FROM pg_stat_activity a
                WHERE a.datname = current_database() AND a.pid <> pg_backend_pid()
                """;
            await using var cmd = new NpgsqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("app", expectedWaiter);
            return (string)(await cmd.ExecuteScalarAsync(ct) ?? "no diagnostic output");
        }
        private string _lastActivity = "not queried";
    }
}
