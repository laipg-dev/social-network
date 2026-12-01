using Microsoft.EntityFrameworkCore;
using SocialNetwork.Application.Common.Exceptions;
using SocialNetwork.Application.Content.Bookmarks.Interfaces;
using SocialNetwork.Application.Content.Posts.Responses;
using SocialNetwork.Domain.Content.Entities;
using SocialNetwork.Infrastructure.Persistence;
using SocialNetwork.Application.Content.Posts.Interfaces;

namespace SocialNetwork.Infrastructure.Content.Bookmarks;

public sealed class BookmarkService(AppDbContext dbContext, IPostAccessService postAccess) : IBookmarkService
{
    public async Task<bool> SaveAsync(
        Guid postId,
        Guid userId,
        CancellationToken cancellationToken)
    {
        await postAccess.EnsureCanViewAsync(postId,userId,cancellationToken);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await LockCommunityAndRecheckAsync(postId, userId, cancellationToken);

        // A read-then-insert races when two tabs save the same post at once.
        // Let the composite primary key arbitrate atomically so both requests
        // remain idempotent instead of surfacing a duplicate-key error.
        await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Bookmarks" ("UserId", "PostId", "CreatedAt")
            VALUES ({userId}, {postId}, {DateTime.UtcNow})
            ON CONFLICT ("UserId", "PostId") DO NOTHING
            """, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return true;
    }

    public async Task<bool> RemoveAsync(
        Guid postId,
        Guid userId,
        CancellationToken cancellationToken)
    {
        await postAccess.EnsureCanViewAsync(postId,userId,cancellationToken);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await LockCommunityAndRecheckAsync(postId, userId, cancellationToken);
        // A direct delete makes concurrent removals idempotent even when both
        // requests observed the row before either delete committed.
        await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            DELETE FROM "Bookmarks" WHERE "UserId" = {userId} AND "PostId" = {postId}
            """, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return false;
    }

    public Task<bool> IsSavedAsync(
        Guid postId,
        Guid userId,
        CancellationToken cancellationToken) => IsSavedAuthorizedAsync(postId,userId,cancellationToken);

    private async Task<bool> IsSavedAuthorizedAsync(Guid postId,Guid userId,CancellationToken ct)
    {
        await postAccess.EnsureCanViewAsync(postId,userId,ct);
        return await dbContext.Bookmarks.AnyAsync(
            item => item.PostId == postId &&
                    item.UserId == userId &&
                    item.Post.Status == "ACTIVE",
            ct);
    }

    public async Task<PostPageResponse> GetPageAsync(
        Guid userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 50);

        var query = dbContext.Bookmarks
            .AsNoTracking()
            .Where(item => item.UserId == userId && item.Post.Status == "ACTIVE")
            .OrderByDescending(item => item.CreatedAt);

        var candidates = await query
            .Include(item => item.Post)
                .ThenInclude(post => post.Author)
            .Include(item => item.Post)
                .ThenInclude(post => post.Author.Profile)
            .Select(item => item.Post)
            .ToListAsync(cancellationToken);
        var accessible=new List<Post>();foreach(var post in candidates){try{await postAccess.EnsureCanViewAsync(post.Id,userId,cancellationToken);accessible.Add(post);}catch(NotFoundException){}}
        var totalCount=accessible.Count;
        var allowed=accessible.Skip((page-1)*pageSize).Take(pageSize).ToList();

        return new(
            allowed.Select(Map).ToList(),
            page,
            pageSize,
            totalCount,
            (int)Math.Ceiling(totalCount / (double)pageSize));
    }

    private async Task EnsureActivePostAsync(Guid postId, CancellationToken cancellationToken)
    {
        if (!await dbContext.Posts.AnyAsync(
                post => post.Id == postId && post.Status == "ACTIVE",
                cancellationToken))
            throw new NotFoundException("Post", postId);
    }

    private async Task LockCommunityAndRecheckAsync(Guid postId, Guid userId, CancellationToken cancellationToken)
    {
        var communityId = await dbContext.Posts.AsNoTracking().Where(post => post.Id == postId)
            .Select(post => post.CommunityId).SingleOrDefaultAsync(cancellationToken);
        // CommunityId is nullable, so test existence separately when null is returned.
        if (communityId is null && !await dbContext.Posts.AnyAsync(post => post.Id == postId, cancellationToken))
            throw new NotFoundException("Post", postId);
        if (communityId is Guid id)
            await CommunityTransactionLock.AcquireAsync(dbContext, id, cancellationToken);
        await postAccess.EnsureCanViewAsync(postId, userId, cancellationToken);
    }

    private static PostResponse Map(Post post) => new()
    {
        Id = post.Id,
        Content = post.Content,
        Visibility = post.Visibility,
        CreatedAt = post.CreatedAt,
        UpdatedAt = post.UpdatedAt,
        AuthorId = post.AuthorId,
        AuthorUsername = post.Author?.Username,
        AuthorDisplayName = post.Author?.Profile?.DisplayName,
        AuthorAvatarUrl = post.Author?.Profile?.AvatarUrl,
        CommunityId = post.CommunityId,
        Status = post.Status
    };
}
