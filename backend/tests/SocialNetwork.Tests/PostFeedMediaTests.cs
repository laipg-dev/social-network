using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SocialNetwork.Api.Controllers;
using SocialNetwork.Application.Common.Storage;
using SocialNetwork.Application.Content.Posts.Responses;
using SocialNetwork.Application.Common.Interfaces;
using SocialNetwork.Domain.Content.Entities;
using SocialNetwork.Domain.Identity.Entities;
using SocialNetwork.Infrastructure.Content.Media;
using SocialNetwork.Infrastructure.Identity;
using SocialNetwork.Infrastructure.Persistence;
using SocialNetwork.Infrastructure.Persistence.Repositories;
using SocialNetwork.Infrastructure.Storage;
using Xunit;

namespace SocialNetwork.Tests;

public sealed class PostFeedMediaTests : IDisposable
{
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "social-network-feed-media", Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public async Task FeedReturnsEveryMediaItemWithBackendSignedUrl(int mediaCount)
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options);
        var author = new User { Username = "feed-media", Email = $"feed-{Guid.NewGuid():N}@example.test" };
        var post = new Post { Author = author, AuthorId = author.Id, Visibility = "PUBLIC", Content = "post with images" };
        var storage = CreateStorage();
        for (var i = 0; i < mediaCount; i++)
        {
            await using var content = new MemoryStream([1, 2, 3]);
            var stored = await storage.UploadAsync(new FileUploadRequest(content, $"image-{i}.jpg", "image/jpeg", content.Length), "posts");
            post.Media.Add(new PostMedia { Post = post, PostId = post.Id, StorageKey = stored.StorageKey, MediaType = "image/jpeg", Position = i });
        }
        db.Add(post);
        await db.SaveChangesAsync();

        var postAccess = new PostAccessService(db);
        var postService = new SocialNetwork.Application.Content.Posts.Services.PostService(
            new PostRepository(db), postAccess, null!);
        var mediaService = new PostMediaService(db, storage, postAccess, postService,
            NullLogger<PostMediaService>.Instance);
        var controller = new PostsController(postService, new GuestCurrentUser(), mediaService)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.HttpContext.Request.Scheme = "https";
        controller.HttpContext.Request.Host = new HostString("api.example.test");

        var action = await controller.GetPage(null, 1, 20);
        var page = Assert.IsType<PostPageResponse>(Assert.IsType<OkObjectResult>(action.Result).Value);
        var returned = Assert.Single(page.Items);

        Assert.Equal(mediaCount, returned.Media.Count);
        Assert.All(returned.Media, media => Assert.StartsWith("/api/media/posts/", media.Url));
        Assert.All(returned.Media, media => Assert.NotNull(media.ExpiresAtUtc));
        foreach (var media in returned.Media)
        {
            var query = new Uri(new Uri("https://api.example.test"), media.Url!).Query.TrimStart('?');
            var values = query.Split('&').Select(part => part.Split('=', 2)).ToDictionary(pair => pair[0], pair => Uri.UnescapeDataString(pair[1]));
            await using var opened = await storage.OpenSignedReadAsync($"posts/{media.Url!.Split("/api/media/posts/")[1].Split('?')[0]}",
                long.Parse(values["expires"]), values["token"]);
            Assert.Equal(new byte[] { 1, 2, 3 }, await ReadAllAsync(opened));
        }
    }

    [Fact]
    public async Task ThreeImagePostCreatedThroughMediaServiceAppearsInFeedWithSignedUrls()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);
        var author = new User { Username = "new-feed-media", Email = $"new-feed-{Guid.NewGuid():N}@example.test" };
        db.Users.Add(author);
        await db.SaveChangesAsync();
        var storage = CreateStorage();
        var access = new PostAccessService(db);
        var posts = new SocialNetwork.Application.Content.Posts.Services.PostService(new PostRepository(db), access, null!);
        var mediaService = new PostMediaService(db, storage, access, posts, NullLogger<PostMediaService>.Instance);
        var files = Enumerable.Range(0, 3).Select(index => new FileUploadRequest(
            new MemoryStream([0xff, 0xd8, 0xff, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
            $"image-{index}.jpg", "image/jpeg", 12)).ToArray();
        try
        {
            var created = await mediaService.CreatePostWithMediaAsync(author.Id,
                new SocialNetwork.Application.Content.Posts.Requests.CreatePostRequest { Content = "three images", Visibility = "PUBLIC" },
                files, new Uri("https://api.example.test"), default);
            Assert.Equal(3, created.Media.Count);

            var controller = new PostsController(posts, new GuestCurrentUser(), mediaService)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
            };
            controller.HttpContext.Request.Scheme = "https";
            controller.HttpContext.Request.Host = new HostString("api.example.test");
            var action = await controller.GetPage(null, 1, 20);
            var page = Assert.IsType<PostPageResponse>(Assert.IsType<OkObjectResult>(action.Result).Value);
            var returned = Assert.Single(page.Items);
            Assert.Equal(3, returned.Media.Count);
            Assert.All(returned.Media, media => Assert.StartsWith("/api/media/posts/", media.Url));
        }
        finally
        {
            foreach (var file in files) await file.Content.DisposeAsync();
        }
    }

    [Fact]
    public async Task FeedReturnsEmptyMediaListForPostWithoutImages()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options);
        var author = new User { Username = "feed-no-media", Email = $"feed-{Guid.NewGuid():N}@example.test" };
        var post = new Post { Author = author, AuthorId = author.Id, Visibility = "PUBLIC", Content = "text only" };
        db.Add(post);
        await db.SaveChangesAsync();

        var postAccess = new PostAccessService(db);
        var postService = new SocialNetwork.Application.Content.Posts.Services.PostService(new PostRepository(db), postAccess, null!);
        var mediaService = new PostMediaService(db, CreateStorage(), postAccess, postService,
            NullLogger<PostMediaService>.Instance);
        var controller = new PostsController(postService, new GuestCurrentUser(), mediaService)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.HttpContext.Request.Scheme = "https";
        controller.HttpContext.Request.Host = new HostString("api.example.test");

        var action = await controller.GetPage(null, 1, 20);
        var page = Assert.IsType<PostPageResponse>(Assert.IsType<OkObjectResult>(action.Result).Value);
        Assert.Empty(Assert.Single(page.Items).Media);
    }

    [Fact]
    public async Task FeedOmitsMissingStoredObjectWithoutFailingOrDeletingMediaRow()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options);
        var author = new User { Username = "missing-feed-media", Email = $"missing-{Guid.NewGuid():N}@example.test" };
        var missingMedia = new PostMedia { StorageKey = $"posts/{Guid.NewGuid():N}", MediaType = "image/jpeg" };
        var post = new Post { Author = author, AuthorId = author.Id, Visibility = "PUBLIC", Content = "missing object", Media = [missingMedia] };
        missingMedia.Post = post;
        missingMedia.PostId = post.Id;
        db.Add(post);
        await db.SaveChangesAsync();

        var access = new PostAccessService(db);
        var postService = new SocialNetwork.Application.Content.Posts.Services.PostService(new PostRepository(db), access, null!);
        var mediaService = new PostMediaService(db, CreateStorage(), access, postService, NullLogger<PostMediaService>.Instance);
        var controller = new PostsController(postService, new GuestCurrentUser(), mediaService)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.HttpContext.Request.Scheme = "https";
        controller.HttpContext.Request.Host = new HostString("api.example.test");

        var action = await controller.GetPage(null, 1, 20);
        var page = Assert.IsType<PostPageResponse>(Assert.IsType<OkObjectResult>(action.Result).Value);
        Assert.Empty(Assert.Single(page.Items).Media);
        Assert.True(await db.PostMedia.AnyAsync(media => media.Id == missingMedia.Id));
    }

    private sealed class GuestCurrentUser : ICurrentUser
    {
        public Guid UserId => Guid.Empty;
        public string? Email => null;
        public string? Username => null;
        public bool IsAuthenticated => false;
    }

    private LocalFileStorage CreateStorage() => new(Options.Create(new StorageOptions
    {
        RootPath = "private-media",
        SigningKey = "feed-test-signing-key-at-least-32-bytes",
        SignedUrlExpirationMinutes = 15
    }), new TestHostEnvironment(_storageRoot), NullLogger<LocalFileStorage>.Instance);

    private static async Task<byte[]> ReadAllAsync(Stream stream)
    {
        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory);
        return memory.ToArray();
    }

    public void Dispose()
    {
        if (Directory.Exists(_storageRoot)) Directory.Delete(_storageRoot, recursive: true);
    }

    private sealed class TestHostEnvironment(string contentRoot) : Microsoft.Extensions.Hosting.IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Testing";
        public string ApplicationName { get; set; } = "SocialNetwork.Tests";
        public string ContentRootPath { get; set; } = contentRoot;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = string.Empty;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
}
