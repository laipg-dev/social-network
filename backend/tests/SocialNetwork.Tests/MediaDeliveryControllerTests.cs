using Microsoft.AspNetCore.Mvc;
using SocialNetwork.Api.Controllers;
using SocialNetwork.Application.Common.Storage;
using Xunit;

namespace SocialNetwork.Tests;

public sealed class MediaDeliveryControllerTests
{
    [Theory]
    [InlineData("image/jpeg")]
    [InlineData("image/png")]
    [InlineData("image/webp")]
    [InlineData("image/gif")]
    public async Task DeliversMediaWithStoredContentType(string contentType)
    {
        var storage = new DeliveryStorage(contentType);
        var controller = new MediaDeliveryController(storage);
        var id = Guid.NewGuid().ToString("N");

        var result = Assert.IsType<FileStreamResult>(await controller.Get("posts", id, 9999999999, "signed-token", default));

        Assert.Equal(contentType, result.ContentType);
        Assert.True(storage.Opened);
        Assert.True(storage.MetadataRead);
        await result.FileStream.DisposeAsync();
    }

    private sealed class DeliveryStorage(string contentType) : IStorageService
    {
        public bool Opened { get; private set; }
        public bool MetadataRead { get; private set; }
        public Task<StoredFile> UploadAsync(FileUploadRequest file, string category, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> ExistsAsync(string storageKey, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<StorageObjectMetadata?> GetMetadataAsync(string storageKey, CancellationToken cancellationToken = default)
        {
            MetadataRead = true;
            return Task.FromResult<StorageObjectMetadata?>(new(storageKey, 12, DateTime.UtcNow, contentType));
        }
        public Task<SignedStorageUrl> CreateSignedUrlAsync(string storageKey, Uri requestBaseUri, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Stream> OpenSignedReadAsync(string storageKey, long expiresAt, string signature, CancellationToken cancellationToken = default)
        {
            Opened = true;
            return Task.FromResult<Stream>(new MemoryStream([1, 2, 3]));
        }
    }
}
