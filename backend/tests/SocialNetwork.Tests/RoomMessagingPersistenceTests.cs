using Microsoft.EntityFrameworkCore;
using SocialNetwork.Application.Common.Realtime;
using SocialNetwork.Application.Common.Storage;
using SocialNetwork.Application.Content.Communities.Authorization;
using SocialNetwork.Application.Content.Communities.Interfaces;
using SocialNetwork.Application.Content.Messaging.RoomMessages;
using SocialNetwork.Application.Common.Exceptions;
using SocialNetwork.Domain.Communities.Entities;
using SocialNetwork.Domain.Communities.Enums;
using SocialNetwork.Domain.Identity.Entities;
using SocialNetwork.Domain.Messaging.Entities;
using SocialNetwork.Infrastructure.Persistence;
using SocialNetwork.Infrastructure.Messaging;
using Xunit;

namespace SocialNetwork.Tests;

public sealed class RoomMessagingPersistenceTests
{
    [Fact]
    public async Task OneReactionPerUserAndMessageIsEnforcedByCompositeKey()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var message = Guid.NewGuid(); var user = Guid.NewGuid();
        await using (var first = new AppDbContext(options))
        {
            first.RoomMessageReactions.Add(new RoomMessageReaction { MessageId = message, UserId = user, Type = "LIKE" });
            await first.SaveChangesAsync();
        }
        await using var second = new AppDbContext(options);
        second.RoomMessageReactions.Add(new RoomMessageReaction { MessageId = message, UserId = user, Type = "HEART" });
        await Assert.ThrowsAsync<ArgumentException>(() => second.SaveChangesAsync());
    }

    [Fact]
    public void MessageHistoryHasStableCompositeCursorIndex()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        using var db = new AppDbContext(options);
        var indexes = db.Model.FindEntityType(typeof(RoomMessage))!.GetIndexes();
        Assert.Contains(indexes, index => index.Properties.Select(p => p.Name)
            .SequenceEqual(new[] { nameof(RoomMessage.RoomId), nameof(RoomMessage.CreatedAt), nameof(RoomMessage.Id) }));
    }

    [Fact]
    public void PostgreSqlSearchAndCursorExpressionsTranslate()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql("Host=localhost;Database=translation_only;Username=unused;Password=unused").Options;
        using var db = new AppDbContext(options);
        var roomId = Guid.NewGuid(); var beforeId = Guid.NewGuid(); var before = DateTime.UtcNow;
        var sql = db.RoomMessages.Where(x => x.RoomId == roomId && x.DeletedAt == null && x.QuarantinedAt == null
            && (x.CreatedAt < before || x.CreatedAt == before && x.Id.CompareTo(beforeId) < 0)
            && EF.Functions.ILike(x.Content!, "%needle%"))
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Take(25).ToQueryString();
        Assert.Contains("ILIKE", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ORDER BY", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("RoomId", sql);
    }

    [Fact]
    public async Task EmptyMessageIsRejectedBeforePersistence()
    {
        await using var db = CreateDb();
        var service = new RoomMessageService(db, new TestAuthorization(), new TestRealtime(), new TestStorage());
        await Assert.ThrowsAsync<ValidationException>(() => service.CreateAsync(Guid.NewGuid(), Guid.NewGuid(), new(null), [], default));
        Assert.Empty(db.RoomMessages);
    }

    [Fact]
    public async Task ModeratorCannotEditAnotherUsersOriginalMessage()
    {
        await using var db = CreateDb();
        var roomId = Guid.NewGuid(); var authorId = Guid.NewGuid(); var moderatorId = Guid.NewGuid();
        db.Rooms.Add(new Room { Id = roomId, CommunityId = Guid.NewGuid(), Name = "test" });
        var message = new RoomMessage { RoomId = roomId, SenderId = authorId, Content = "original" };
        db.RoomMessages.Add(message); await db.SaveChangesAsync();
        var service = new RoomMessageService(db, new TestAuthorization(), new TestRealtime(), new TestStorage());
        await Assert.ThrowsAsync<ForbiddenException>(() => service.EditAsync(moderatorId, message.Id, new("changed"), default));
        Assert.Equal("original", await db.RoomMessages.Where(x => x.Id == message.Id).Select(x => x.Content).SingleAsync());
    }

    [Fact]
    public async Task ImageUploadRejectsInvalidSignatureBeforeStorage()
    {
        await using var db = CreateDb(); var storage = new TestStorage();
        var service = new RoomMessageService(db, new TestAuthorization(), new TestRealtime(), storage);
        var invalid = new RoomMessageImage(new MemoryStream("not an image"u8.ToArray()), "photo.png");
        await Assert.ThrowsAsync<ValidationException>(() => service.CreateAsync(Guid.NewGuid(), Guid.NewGuid(), new(null), [invalid], default));
        Assert.Equal(0, storage.UploadCount);
    }

    [Fact]
    public async Task ImageUploadEnforcesCountAndActualByteLimits()
    {
        await using var db = CreateDb(); var storage = new TestStorage();
        var service = new RoomMessageService(db, new TestAuthorization(), new TestRealtime(), storage);
        var six = Enumerable.Range(0, 6).Select(_ => new RoomMessageImage(new MemoryStream([]), "a.png")).ToArray();
        await Assert.ThrowsAsync<ValidationException>(() => service.CreateAsync(Guid.NewGuid(), Guid.NewGuid(), new(null), six, default));
        var oversized = new RoomMessageImage(new MemoryStream(new byte[10 * 1024 * 1024 + 1]), "large.png");
        await Assert.ThrowsAsync<ValidationException>(() => service.CreateAsync(Guid.NewGuid(), Guid.NewGuid(), new(null), [oversized], default));
        Assert.Equal(0, storage.UploadCount);
    }

    [Fact]
    public async Task FailedMessagePersistenceCompensatesUploadedObjects()
    {
        await using var db = CreateDb(); var storage = new TestStorage();
        var service = new RoomMessageService(db, new TestAuthorization(), new TestRealtime(), storage);
        var png = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 0 };
        var image = new RoomMessageImage(new MemoryStream(png), "photo.png");
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateAsync(Guid.NewGuid(), Guid.NewGuid(), new(null), [image], default));
        Assert.Equal(1, storage.UploadCount);
        Assert.Equal(1, storage.DeleteCount);
    }

    [Fact]
    public async Task BlockedMemberMessagesRemainVisibleButDirectReplyIsRejected()
    {
        await using var db = CreateDb();
        var roomId = Guid.NewGuid(); var author = Guid.NewGuid(); var viewer = Guid.NewGuid();
        db.Rooms.Add(new Room { Id = roomId, CommunityId = Guid.NewGuid(), Name = "shared" });
        var parent = new RoomMessage { RoomId = roomId, SenderId = author, Content = "still visible" };
        db.RoomMessages.Add(parent); db.UserBlocks.Add(new UserBlock { BlockerId = viewer, BlockedId = author });
        await db.SaveChangesAsync();
        var service = new RoomMessageService(db, new TestAuthorization(), new TestRealtime(), new TestStorage());
        var page = await service.HistoryAsync(viewer, roomId, null, null, 20, default);
        Assert.Contains(page.Items, x => x.Id == parent.Id && x.Content == "still visible");
        await Assert.ThrowsAsync<ForbiddenException>(() => service.CreateAsync(viewer, roomId, new("reply", parent.Id), [], default));
        await Assert.ThrowsAsync<ForbiddenException>(() => service.SetReactionAsync(viewer, parent.Id, "LIKE", default));
    }

    private static AppDbContext CreateDb() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private sealed class TestAuthorization : ICommunityAuthorization
    {
        public Task<CommunityAccess> GetAccessAsync(Guid communityId, Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(new CommunityAccess { IsMember = true });
        public Task<CommunityAccess> RequireCommunityPermissionAsync(Guid communityId, Guid userId, string permission, CancellationToken cancellationToken = default) => GetAccessAsync(communityId, userId, cancellationToken);
        public Task<RoomAccess> GetRoomAccessAsync(Guid roomId, Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(new RoomAccess { CanView = true, Permissions = [CommunityPermissions.MessageSend, CommunityPermissions.MessageDeleteAny, CommunityPermissions.MessageDeleteOwn] });
        public Task<IReadOnlyDictionary<Guid, RoomAccess>> GetRoomAccessesAsync(Guid communityId, Guid userId, IReadOnlyCollection<Guid> roomIds, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyDictionary<Guid, RoomAccess>>(new Dictionary<Guid, RoomAccess>());
        public Task<RoomAccess> RequireRoomPermissionAsync(Guid roomId, Guid userId, string permission, CancellationToken cancellationToken = default) => GetRoomAccessAsync(roomId, userId, cancellationToken);
    }

    private sealed class TestRealtime : IRealtimeEventPublisher
    {
        public Task PublishTransientAsync(RealtimeDelivery delivery, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task EnqueueDurableAsync(RealtimeDelivery delivery, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class TestStorage : IStorageService
    {
        public int UploadCount { get; private set; }
        public int DeleteCount { get; private set; }
        public Task<StoredFile> UploadAsync(FileUploadRequest file, string category, CancellationToken cancellationToken = default) { UploadCount++; return Task.FromResult(new StoredFile($"test/{UploadCount}")); }
        public Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default) { DeleteCount++; return Task.CompletedTask; }
        public Task<bool> ExistsAsync(string storageKey, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<StorageObjectMetadata?> GetMetadataAsync(string storageKey, CancellationToken cancellationToken = default) => Task.FromResult<StorageObjectMetadata?>(null);
        public Task<SignedStorageUrl> CreateSignedUrlAsync(string storageKey, Uri requestBaseUri, CancellationToken cancellationToken = default) => Task.FromResult(new SignedStorageUrl("/signed", DateTime.UtcNow.AddMinutes(15)));
        public Task<Stream> OpenSignedReadAsync(string storageKey, long expiresAt, string signature, CancellationToken cancellationToken = default) => Task.FromResult<Stream>(Stream.Null);
    }
}
