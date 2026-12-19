using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using SocialNetwork.Application.Common.Exceptions;
using SocialNetwork.Application.Common.Realtime;
using SocialNetwork.Application.Content.Messaging.DirectMessages;
using SocialNetwork.Domain.Identity.Entities;
using SocialNetwork.Domain.Messaging.Entities;
using SocialNetwork.Infrastructure.Messaging;
using SocialNetwork.Infrastructure.Persistence;
using SocialNetwork.Infrastructure.Realtime;
using SocialNetwork.Infrastructure.Migrations;
using Microsoft.EntityFrameworkCore.Migrations;
using System.Reflection;
using Xunit;

namespace SocialNetwork.Tests;

[CollectionDefinition("M5 PostgreSQL", DisableParallelization = true)]
public sealed class M5PostgreSqlCollection { }

internal sealed class M5PostgreSqlFactAttribute : FactAttribute
{
    public M5PostgreSqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("G2_POSTGRES_TEST_CONNECTION")))
            Skip = "Set G2_POSTGRES_TEST_CONNECTION to the dedicated disposable PostgreSQL database on port 55432.";
    }
}

[Collection("M5 PostgreSQL")]
public sealed class DirectMessagePostgreSqlTests
{
    private static readonly string? Connection = Environment.GetEnvironmentVariable("G2_POSTGRES_TEST_CONNECTION");

    [Fact]
    public void MigrationAndModelHaveUniquePairIndexForeignKeysAndNarrowRollback()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql("Host=localhost;Database=ignore;Username=ignore").Options);
        var conversation = db.Model.FindEntityType(typeof(Conversation))!;
        Assert.Contains(conversation.GetIndexes(), x => x.IsUnique && x.Properties.Single().Name == "DirectPairKey");
        Assert.Equal(2, db.Model.FindEntityType(typeof(ConversationMember))!.GetForeignKeys().Count());
        Assert.Contains(db.Model.FindEntityType(typeof(DirectMessage))!.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(Conversation));
        Assert.Contains(db.Model.FindEntityType(typeof(DirectMessage))!.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(User));

        var migration = new SocialNetwork.Infrastructure.Persistence.Migrations.M5DirectMessaging();
        var downBuilder = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
        typeof(Migration).GetMethod("Down", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(migration, [downBuilder]);
        Assert.Contains(downBuilder.Operations, x => x is Microsoft.EntityFrameworkCore.Migrations.Operations.DropIndexOperation i && i.Name == "IX_Conversations_DirectPairKey");
        Assert.Equal(3, downBuilder.Operations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.DropColumnOperation>().Count());
        var upBuilder = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
        typeof(Migration).GetMethod("Up", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(migration, [upBuilder]);
        Assert.Contains(upBuilder.Operations, x => x is Microsoft.EntityFrameworkCore.Migrations.Operations.CreateIndexOperation i && i.IsUnique && i.Columns.SequenceEqual(["DirectPairKey"]));

        var groupMigration = new SocialNetwork.Infrastructure.Migrations.P12GroupConversations();
        var groupUp = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
        typeof(Migration).GetMethod("Up", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(groupMigration, [groupUp]);
        Assert.Contains(groupUp.Operations, x => x is Microsoft.EntityFrameworkCore.Migrations.Operations.AddColumnOperation c && c.Name == "Role" && c.Table == "ConversationMembers");
        var groupDown = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
        typeof(Migration).GetMethod("Down", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(groupMigration, [groupDown]);
        Assert.Contains(groupDown.Operations, x => x is Microsoft.EntityFrameworkCore.Migrations.Operations.DropColumnOperation c && c.Name == "Role" && c.Table == "ConversationMembers");
    }

    [M5PostgreSqlFact]
    public async Task ConversationListingTranslatesOnPostgresAndPreservesSummariesAndFiltering()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var (alice, bob, carol) = await fx.SeedUsersAsync();
        var service = fx.Service("listing-postgres");
        var olderDirect = await service.GetOrCreateConversationAsync(alice, bob, default);
        var newerDirect = await service.GetOrCreateConversationAsync(alice, carol, default);
        var group = await service.CreateGroupAsync(alice, new CreateGroupConversationRequest("Listing group", [bob, carol]), default);

        await service.SendAsync(bob, olderDirect, "older preview", default);
        await service.SendAsync(carol, newerDirect, "newer preview", default);
        await service.SendAsync(bob, group.Id, "group preview", default);

        var beforeRead = await fx.Service("listing-before-read").ListConversationsAsync(alice, default);
        Assert.Equal(new[] { group.Id, newerDirect, olderDirect }, beforeRead.Select(x => x.Id));
        Assert.Equal("newer preview", beforeRead[1].LastMessage);
        Assert.Equal(1, beforeRead[1].UnreadCount);
        Assert.Equal("group preview", beforeRead[0].LastMessage);
        Assert.Equal(1, beforeRead[0].UnreadCount);
        Assert.Equal(3, beforeRead[0].MemberCount);

        var blockDb = fx.Context("listing-block");
        blockDb.UserBlocks.Add(new UserBlock { BlockerId = alice, BlockedId = carol });
        await blockDb.SaveChangesAsync();
        var afterBlock = await fx.Service("listing-after-block").ListConversationsAsync(alice, default);
        Assert.Equal(new[] { group.Id, olderDirect }, afterBlock.Select(x => x.Id));
        Assert.Equal(olderDirect, (await fx.Service("listing-get").GetConversationAsync(alice, olderDirect, default)).Id);
        await Assert.ThrowsAsync<NotFoundException>(() => fx.Service("listing-get-blocked").GetConversationAsync(alice, newerDirect, default));
        Assert.Empty(await fx.Service("listing-empty").ListConversationsAsync(Guid.NewGuid(), default));
    }

    [M5PostgreSqlFact]
    public async Task ConversationMessageHistoryReadStateAndOutboxPersistForParticipants()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var (alice, bob, outsider) = await fx.SeedUsersAsync();
        var id1 = await fx.Service("create").GetOrCreateConversationAsync(alice, bob, default);
        var id2 = await fx.Service("retrieve").GetOrCreateConversationAsync(bob, alice, default);
        Assert.Equal(id1, id2);
        Assert.Equal(id1, (await fx.Service("details").GetConversationAsync(alice, id1, default)).Id);
        Assert.Equal(1, await fx.Context("unique-pair").Conversations.CountAsync(x => x.DirectPairKey == PairKey(alice, bob)));
        await Assert.ThrowsAsync<NotFoundException>(() => fx.Service("unauthorized-details").GetConversationAsync(outsider, id1, default));
        await Assert.ThrowsAsync<NotFoundException>(() => fx.Service("unauthorized-history").HistoryAsync(outsider, id1, null, null, 20, default));

        var service = fx.Service("messages");
        var sent = new List<Guid>();
        for (var n = 0; n < 5; n++) sent.Add((await service.SendAsync(alice, id1, $"message-{n}", default)).Id);
        var firstPage = await fx.Service("page-one").HistoryAsync(bob, id1, null, null, 2, default);
        Assert.Equal(2, firstPage.Items.Count);
        Assert.NotNull(firstPage.NextCursor);
        var (cursorTime, cursorId) = ParseCursor(firstPage.NextCursor!);
        var secondPage = await fx.Service("page-two").HistoryAsync(bob, id1, cursorTime, cursorId, 2, default);
        Assert.Equal(2, secondPage.Items.Count);
        Assert.Empty(firstPage.Items.Select(x => x.Id).Intersect(secondPage.Items.Select(x => x.Id)));

        var beforeRead = await fx.Service("unread").ListConversationsAsync(bob, default);
        Assert.Equal(5, Assert.Single(beforeRead).UnreadCount);
        Assert.Equal(5, await fx.Service("mark-read").MarkReadAsync(bob, id1, default));
        Assert.Equal(0, Assert.Single(await fx.Service("read-count").ListConversationsAsync(bob, default)).UnreadCount);

        var edited = await fx.Service("edit").EditAsync(alice, sent[0], "edited", default);
        Assert.Equal("edited", edited.Content);
        await Assert.ThrowsAsync<ForbiddenException>(() => fx.Service("wrong-owner-edit").EditAsync(bob, sent[0], "no", default));
        await fx.Service("delete").DeleteAsync(alice, sent[1], default);
        await Assert.ThrowsAsync<ForbiddenException>(() => fx.Service("wrong-owner-delete").DeleteAsync(bob, sent[2], default));
        var deleted = await fx.Context("deleted-state").DirectMessages.AsNoTracking().SingleAsync(x => x.Id == sent[1]);
        Assert.NotNull(deleted.DeletedAt);
        Assert.Null(deleted.Content);

        var outbox = await fx.Context("outbox").RealtimeOutboxMessages.AsNoTracking()
            .Where(x => x.EventType.StartsWith("Direct") && x.PayloadJson.Contains(id1.ToString())).ToListAsync();
        Assert.Equal(8, outbox.Count); // five sends, one edit, one delete, one read update
        Assert.Equal(outbox.Count, outbox.Select(x => x.Id).Distinct().Count());
        foreach (var row in outbox)
        {
            var recipients = JsonSerializer.Deserialize<Guid[]>(row.RecipientUserIdsJson)!;
            Assert.Equal(new[] { alice, bob }.Order().ToArray(), recipients.Order().ToArray());
        }
        var beforeInvalid = await fx.Context("invalid-count").DirectMessages.CountAsync();
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service("invalid-send").SendAsync(alice, id1, "  ", default));
        Assert.Equal(beforeInvalid, await fx.Context("invalid-check").DirectMessages.CountAsync());
    }

    [M5PostgreSqlFact]
    public async Task DirectMessageDeletionAllowsBeforeBoundaryAndRejectsAtOrAfterFifteenMinutes()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var (alice, bob, _) = await fx.SeedUsersAsync();
        var conversationId = await fx.Service("delete-window-conversation").GetOrCreateConversationAsync(alice, bob, default);
        var service = fx.Service("delete-window");
        var recent = await service.SendAsync(alice, conversationId, "recent", default);
        await service.DeleteAsync(alice, recent.Id, default);

        var boundary = await service.SendAsync(alice, conversationId, "boundary", default);
        var older = await service.SendAsync(alice, conversationId, "older", default);
        var createdUtc = DateTime.UtcNow;
        await fx.Context("set-delete-boundary").DirectMessages.Where(x => x.Id == boundary.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.CreatedAt, createdUtc.AddMinutes(-15)));
        await fx.Context("set-delete-old").DirectMessages.Where(x => x.Id == older.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.CreatedAt, createdUtc.AddMinutes(-15).AddTicks(-1)));

        await Assert.ThrowsAsync<BusinessRuleException>(() => fx.Service("delete-at-boundary").DeleteAsync(alice, boundary.Id, default));
        await Assert.ThrowsAsync<BusinessRuleException>(() => fx.Service("delete-after-boundary").DeleteAsync(alice, older.Id, default));
        Assert.Null((await fx.Context("boundary-preserved").DirectMessages.AsNoTracking().SingleAsync(x => x.Id == boundary.Id)).DeletedAt);
        Assert.Null((await fx.Context("old-preserved").DirectMessages.AsNoTracking().SingleAsync(x => x.Id == older.Id)).DeletedAt);
        Assert.NotNull((await fx.Context("recent-deleted").DirectMessages.AsNoTracking().SingleAsync(x => x.Id == recent.Id)).DeletedAt);
    }

    [M5PostgreSqlFact]
    public async Task ConcurrentDirectMessageDeletionProducesOneTombstoneAndOneRealtimeEvent()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var (alice, bob, _) = await fx.SeedUsersAsync();
        var conversationId = await fx.Service("concurrent-delete-conversation").GetOrCreateConversationAsync(alice, bob, default);
        var message = await fx.Service("concurrent-delete-send").SendAsync(alice, conversationId, "delete once", default);
        await Task.WhenAll(
            fx.Service("concurrent-delete-a").DeleteAsync(alice, message.Id, default),
            fx.Service("concurrent-delete-b").DeleteAsync(alice, message.Id, default));
        Assert.NotNull((await fx.Context("concurrent-delete-state").DirectMessages.AsNoTracking().SingleAsync(x => x.Id == message.Id)).DeletedAt);
        Assert.Equal(1, await fx.Context("concurrent-delete-event").RealtimeOutboxMessages.CountAsync(x =>
            x.EventType == "DirectMessageDeleted" && x.PayloadJson.Contains(message.Id.ToString())));
    }

    [M5PostgreSqlFact]
    public async Task DirectMessageDeletionRejectsOtherParticipantAndRetryKeepsBothRecipientsUpdatedOnce()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var (alice, bob, _) = await fx.SeedUsersAsync();
        var conversationId = await fx.Service("delete-authorization-conversation").GetOrCreateConversationAsync(alice, bob, default);
        var message = await fx.Service("delete-authorization-send").SendAsync(alice, conversationId, "sender only", default);

        await Assert.ThrowsAsync<ForbiddenException>(() => fx.Service("delete-other-sender").DeleteAsync(bob, message.Id, default));
        await fx.Service("delete-authorized").DeleteAsync(alice, message.Id, default);
        await fx.Service("delete-idempotent-retry").DeleteAsync(alice, message.Id, default);

        var events = await fx.Context("delete-realtime-events").RealtimeOutboxMessages.AsNoTracking()
            .Where(x => x.EventType == "DirectMessageDeleted" && x.PayloadJson.Contains(message.Id.ToString())).ToArrayAsync();
        var evt = Assert.Single(events);
        var recipients = JsonSerializer.Deserialize<Guid[]>(evt.RecipientUserIdsJson)!;
        Assert.Equal(new[] { alice, bob }.Order().ToArray(), recipients.Order().ToArray());
        var stored = await fx.Context("delete-authorization-state").DirectMessages.AsNoTracking().SingleAsync(x => x.Id == message.Id);
        Assert.NotNull(stored.DeletedAt);
        Assert.Null(stored.Content);
    }

    [M5PostgreSqlFact]
    public async Task ConcurrentPairCreationAndMessageSendsRemainUnique()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var (alice, bob, _) = await fx.SeedUsersAsync();
        var creation = await Task.WhenAll(Enumerable.Range(0, 16).Select(i =>
            fx.Service($"concurrent-create-{i}").GetOrCreateConversationAsync(i % 2 == 0 ? alice : bob, i % 2 == 0 ? bob : alice, default)));
        Assert.Single(creation.Distinct());
        var conversationId = creation[0];
        Assert.Equal(1, await fx.Context("pair-count").Conversations.CountAsync(x => x.DirectPairKey == PairKey(alice, bob)));

        var sends = await Task.WhenAll(Enumerable.Range(0, 12).Select(i =>
            fx.Service($"concurrent-send-{i}").SendAsync(i % 2 == 0 ? alice : bob, conversationId, $"parallel-{i}", default)));
        Assert.Equal(12, sends.Select(x => x.Id).Distinct().Count());
        Assert.Equal(12, await fx.Context("send-count").DirectMessages.CountAsync(x => x.ConversationId == conversationId));
        await Task.WhenAll(Enumerable.Range(0, 10).Select(i =>
            fx.Service($"parallel-read-{i}").MarkReadAsync(i % 2 == 0 ? alice : bob, conversationId, default)));
        var read = await fx.Context("read-state").ConversationMembers.AsNoTracking().Where(x => x.ConversationId == conversationId).ToListAsync();
        Assert.All(read, x => Assert.NotNull(x.LastReadAt));

        var target = sends[0];
        var edit = Capture(() => fx.Service("racing-edit").EditAsync(target.SenderId, target.Id, "racing edit", default));
        var delete = Capture(() => fx.Service("racing-delete").DeleteAsync(target.SenderId, target.Id, default));
        await Task.WhenAll(edit, delete);
        var final = await fx.Context("race-final").DirectMessages.AsNoTracking().SingleAsync(x => x.Id == target.Id);
        Assert.NotNull(final.DeletedAt);
        var eventIds = await fx.Context("race-events").RealtimeOutboxMessages.AsNoTracking().Select(x => x.Id).ToListAsync();
        Assert.Equal(eventIds.Count, eventIds.Distinct().Count());
    }

    [M5PostgreSqlFact]
    public async Task FailedOutboxWriteRollsBackMessageAndConversationPreview()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var (alice, bob, _) = await fx.SeedUsersAsync();
        var conversationId = await fx.Service("rollback-conversation").GetOrCreateConversationAsync(alice, bob, default);
        var before = await fx.Context("rollback-before").Conversations.AsNoTracking().SingleAsync(x => x.Id == conversationId);
        var failing = fx.Service("rollback-failure", new FailSecondSaveInterceptor());
        await Assert.ThrowsAsync<InvalidOperationException>(() => failing.SendAsync(alice, conversationId, "must rollback", default));
        Assert.Equal(0, await fx.Context("rollback-message").DirectMessages.CountAsync(x => x.ConversationId == conversationId));
        Assert.Equal(0, await fx.Context("rollback-outbox").RealtimeOutboxMessages.CountAsync(x => x.EventType == "DirectMessageCreated" && x.PayloadJson.Contains(conversationId.ToString())));
        Assert.Equal(before.LastMessageAt, (await fx.Context("rollback-preview").Conversations.AsNoTracking().SingleAsync(x => x.Id == conversationId)).LastMessageAt);
    }

    [M5PostgreSqlFact]
    public async Task GroupMembershipRolesMessagingListingAndOwnerTransferAreEnforced()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var (owner, member, outsider) = await fx.SeedUsersAsync();
        var service = fx.Service("group");
        var group = await service.CreateGroupAsync(owner, new CreateGroupConversationRequest("Project room", [member]), default);
        Assert.Equal(owner, group.OwnerId);
        Assert.Equal("OWNER", Assert.Single(group.Members, x => x.UserId == owner).Role);
        Assert.Equal("MEMBER", Assert.Single(group.Members, x => x.UserId == member).Role);
        await Assert.ThrowsAsync<NotFoundException>(() => service.GetGroupAsync(outsider, group.Id, default));
        await Assert.ThrowsAsync<ForbiddenException>(() => service.RenameGroupAsync(member, group.Id, "Unauthorized", default));

        await service.SetGroupMemberRoleAsync(owner, group.Id, member, "ADMIN", default);
        var listed = await service.ListConversationsAsync(member, default);
        Assert.Equal("GROUP", Assert.Single(listed).Type);
        Assert.Equal("Project room", listed[0].Name);
        var sent = await service.SendAsync(member, group.Id, "hello group", default);
        Assert.Equal("hello group", Assert.Single((await service.HistoryAsync(owner, group.Id, null, null, 20, default)).Items).Content);
        Assert.Equal(1, Assert.Single(await service.ListConversationsAsync(owner, default)).UnreadCount);
        Assert.Equal(1, await service.MarkReadAsync(owner, group.Id, default));
        await service.DeleteAsync(member, sent.Id, default);

        await service.SetGroupMemberRoleAsync(owner, group.Id, member, "OWNER", default);
        await Assert.ThrowsAsync<BusinessRuleException>(() => service.LeaveGroupAsync(member, group.Id, default));
        await service.RemoveGroupMemberAsync(member, group.Id, owner, default);
        await Assert.ThrowsAsync<NotFoundException>(() => service.HistoryAsync(owner, group.Id, null, null, 20, default));
        var removal = await fx.Context("removed-outbox").RealtimeOutboxMessages.AsNoTracking()
            .Where(x => x.EventType == "GroupMemberRemoved" && x.PayloadJson.Contains(group.Id.ToString()))
            .SingleAsync();
        Assert.DoesNotContain(owner, JsonSerializer.Deserialize<Guid[]>(removal.RecipientUserIdsJson)!);
    }

    [M5PostgreSqlFact]
    public async Task GroupCreationRejectsInvalidAndDuplicateIds()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var (owner, member, _) = await fx.SeedUsersAsync();
        var service = fx.Service("group-validation");
        await Assert.ThrowsAsync<ValidationException>(() => service.CreateGroupAsync(owner,
            new CreateGroupConversationRequest("Invalid", [member, Guid.NewGuid()]), default));
        await Assert.ThrowsAsync<ValidationException>(() => service.CreateGroupAsync(owner,
            new CreateGroupConversationRequest("Duplicate", [member, member]), default));
        await Assert.ThrowsAsync<BusinessRuleException>(() => service.CreateGroupAsync(owner,
            new CreateGroupConversationRequest("Too many", Enumerable.Range(0, 51).Select(_ => Guid.NewGuid()).ToArray()), default));
        var group = await service.CreateGroupAsync(owner, new CreateGroupConversationRequest("Single", []), default);
        Assert.Single(group.Members);
    }

    [M5PostgreSqlFact]
    public async Task GroupSelfRemovalAndOwnerDepartureRulesAreEnforced()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var (owner, member, outsider) = await fx.SeedUsersAsync();
        var service = fx.Service("group-self-removal");
        var directId = await service.GetOrCreateConversationAsync(owner, member, default);
        await Assert.ThrowsAsync<NotFoundException>(() => service.RemoveGroupMemberAsync(owner, directId, owner, default));
        Assert.Equal(2, await fx.Context("direct-after-rejected-self-remove").ConversationMembers.CountAsync(x => x.ConversationId == directId));

        var group = await service.CreateGroupAsync(owner, new CreateGroupConversationRequest("Departure", [member]), default);
        await service.RemoveGroupMemberAsync(member, group.Id, member, default);
        await Assert.ThrowsAsync<NotFoundException>(() => service.GetGroupAsync(member, group.Id, default));
        await service.AddGroupMembersAsync(owner, group.Id, [outsider], default);
        await Assert.ThrowsAsync<BusinessRuleException>(() => service.RemoveGroupMemberAsync(owner, group.Id, owner, default));
        await Assert.ThrowsAsync<ForbiddenException>(() => service.RemoveGroupMemberAsync(outsider, group.Id, member, default));
    }

    [Fact]
    public async Task GroupRoleValidationRejectsNullBlankAndUnsupportedValuesBeforeDatabaseWork()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options);
        var service = new DirectMessageService(db, new RealtimeEventPublisher(db, new NullCoordinator()));
        foreach (var role in new string?[] { null, string.Empty, "   ", "OWNERISH" })
            await Assert.ThrowsAsync<ValidationException>(() => service.SetGroupMemberRoleAsync(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), role, default));
    }

    [M5PostgreSqlFact]
    public async Task ConcurrentGroupCreationAndMemberAddsRemainConsistent()
    {
        await using var fx = await Fixture.CreateAsync(Connection!);
        var (owner, member, outsider) = await fx.SeedUsersAsync();
        var created = await Task.WhenAll(Enumerable.Range(0, 8).Select(i =>
            fx.Service($"parallel-group-create-{i}").CreateGroupAsync(owner,
                new CreateGroupConversationRequest($"Group {i}", []), default)));
        Assert.Equal(8, created.Select(x => x.Id).Distinct().Count());

        var race = await Task.WhenAll(
            TryAdd(fx.Service("parallel-add-a"), owner, created[0].Id, member),
            TryAdd(fx.Service("parallel-add-b"), owner, created[0].Id, member));
        Assert.Single(race.Where(x => x));
        Assert.Single(race.Where(x => !x));
        Assert.Equal(2, await fx.Context("parallel-add-count").ConversationMembers.CountAsync(x => x.ConversationId == created[0].Id));
        await fx.Service("parallel-add-outsider").AddGroupMembersAsync(owner, created[0].Id, [outsider], default);
        Assert.Equal(3, await fx.Context("parallel-final-count").ConversationMembers.CountAsync(x => x.ConversationId == created[0].Id));
    }

    private static async Task<bool> TryAdd(IDirectMessageService service, Guid owner, Guid groupId, Guid member)
    {
        try { await service.AddGroupMembersAsync(owner, groupId, [member], default); return true; }
        catch (ConflictException) { return false; }
    }

    private static async Task Capture(Func<Task> operation)
    {
        try { await operation(); }
        catch (BusinessRuleException) { }
    }

    private static (DateTime Time, Guid Id) ParseCursor(string cursor)
    {
        var parts = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(cursor)).Split('|', 2);
        return (DateTime.Parse(parts[0], null, System.Globalization.DateTimeStyles.RoundtripKind), Guid.Parse(parts[1]));
    }
    private static string PairKey(Guid a, Guid b) => string.CompareOrdinal(a.ToString("N"), b.ToString("N")) < 0 ? $"{a:N}:{b:N}" : $"{b:N}:{a:N}";

    private sealed class Fixture(string connection) : IAsyncDisposable
    {
        private readonly List<AppDbContext> contexts = [];
        public static async Task<Fixture> CreateAsync(string connection)
        {
            var parsed = new NpgsqlConnectionStringBuilder(connection);
            if (parsed.Port != 55432 || parsed.Database != "social_network_m4_test")
                throw new InvalidOperationException("M5 tests only permit the dedicated social_network_m4_test database on port 55432.");
            var fixture = new Fixture(connection);
            await using var db = fixture.Context("migrations");
            await db.Database.MigrateAsync();
            return fixture;
        }
        public AppDbContext Context(string name)
        {
            var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(new NpgsqlConnectionStringBuilder(connection)
            { ApplicationName = $"m5-{name}-{Guid.NewGuid():N}", Pooling = false }.ConnectionString).Options;
            var context = new AppDbContext(options); lock (contexts) contexts.Add(context); return context;
        }
        public IDirectMessageService Service(string name) { var db = Context(name); return new DirectMessageService(db, new RealtimeEventPublisher(db, new NullCoordinator())); }
        public IDirectMessageService Service(string name, IInterceptor interceptor) { var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(new NpgsqlConnectionStringBuilder(connection) { ApplicationName = $"m5-{name}-{Guid.NewGuid():N}", Pooling = false }.ConnectionString).AddInterceptors(interceptor).Options; var db = new AppDbContext(options); lock (contexts) contexts.Add(db); return new DirectMessageService(db, new RealtimeEventPublisher(db, new NullCoordinator())); }
        public async Task<(Guid Alice, Guid Bob, Guid Outsider)> SeedUsersAsync()
        {
            var users = Enumerable.Range(0, 3).Select(i => new User
            { Email = $"{Guid.NewGuid():N}@m5.invalid", Username = $"m5{i}{Guid.NewGuid():N}"[..20], PasswordHash = "test" }).ToArray();
            await using var db = Context("seed"); db.Users.AddRange(users); await db.SaveChangesAsync(); return (users[0].Id, users[1].Id, users[2].Id);
        }
        public async ValueTask DisposeAsync() { foreach (var context in contexts) await context.DisposeAsync(); }
    }

    private sealed class NullCoordinator : IRealtimeCoordinator
    {
        public Task<(int RecipientCount, int ConnectionCount)> DeliverAsync(RealtimeDelivery delivery, CancellationToken cancellationToken = default) =>
            Task.FromResult((0, 0));
    }
    private sealed class FailSecondSaveInterceptor : SaveChangesInterceptor
    {
        private int calls;
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        { if (Interlocked.Increment(ref calls) == 2) throw new InvalidOperationException("Injected outbox persistence failure."); return ValueTask.FromResult(result); }
    }
}
