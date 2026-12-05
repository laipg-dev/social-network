using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Amazon.Runtime;
using Amazon.S3;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Mvc;
using SocialNetwork.Api.Controllers;
using SocialNetwork.Application.Common.Storage;
using SocialNetwork.Infrastructure;
using SocialNetwork.Infrastructure.Storage;
using Xunit;

namespace SocialNetwork.Tests;

public sealed class R2FileStorageTests
{
    private const string SigningKey = "automated-test-signing-key-at-least-32-bytes";

    [Fact]
    public async Task UploadsObjectWithLogicalKeyAndDoesNotDisposeCallerStream()
    {
        using var fixture = new FakeR2();
        using var input = new MemoryStream(Encoding.UTF8.GetBytes("r2-upload-body"));

        var stored = await fixture.Storage.UploadAsync(new FileUploadRequest(input, "photo.png", "image/png", input.Length), "posts");

        Assert.Matches("^posts/[0-9a-f]{32}$", stored.StorageKey);
        Assert.Equal("r2-upload-body", Encoding.UTF8.GetString(fixture.Handler.Objects[stored.StorageKey].Body));
        Assert.Equal("image/png", fixture.Handler.Objects[stored.StorageKey].ContentType);
        Assert.Equal("UNSIGNED-PAYLOAD", fixture.Handler.LastContentSha256);
        Assert.Contains("AWS4-HMAC-SHA256", fixture.Handler.LastAuthorization, StringComparison.Ordinal);
        Assert.DoesNotContain("STREAMING-AWS4-HMAC-SHA256-PAYLOAD-TRAILER", fixture.Handler.LastContentSha256, StringComparison.Ordinal);
        Assert.DoesNotContain("aws-chunked", fixture.Handler.LastContentEncoding, StringComparison.OrdinalIgnoreCase);
        Assert.Null(fixture.Handler.LastTrailerHeader);
        Assert.True(input.CanRead);
    }

    [Fact]
    public async Task DownloadsUploadedObjectAndReadsOriginalContent()
    {
        using var fixture = new FakeR2();
        var key = await fixture.UploadAsync("download me");
        var signed = await fixture.Storage.CreateSignedUrlAsync(key, new Uri("https://ignored.example"));
        var (expiry, token) = Parse(signed.Url);

        await using var read = await fixture.Storage.OpenSignedReadAsync(key, expiry, token);
        using var reader = new StreamReader(read);
        Assert.Equal("download me", await reader.ReadToEndAsync());
        Assert.StartsWith($"/api/media/posts/", signed.Url);
        Assert.DoesNotContain("ignored.example", signed.Url);
    }

    [Fact]
    public async Task DeleteRemovesObjectAndExistsDistinguishesMissingObjects()
    {
        using var fixture = new FakeR2();
        var key = await fixture.UploadAsync("remove");

        Assert.True(await fixture.Storage.ExistsAsync(key));
        await fixture.Storage.DeleteAsync(key);
        Assert.False(await fixture.Storage.ExistsAsync(key));
        await fixture.Storage.DeleteAsync(key);
    }

    [Fact]
    public async Task MetadataReturnsObjectDetailsOrNullWhenMissing()
    {
        using var fixture = new FakeR2();
        var key = await fixture.UploadAsync("metadata");

        var metadata = await fixture.Storage.GetMetadataAsync(key);
        Assert.NotNull(metadata);
        Assert.Equal(key, metadata.StorageKey);
        Assert.Equal(8, metadata.Length);
        Assert.Equal("image/png", metadata.ContentType);
        Assert.InRange(Math.Abs((DateTime.UtcNow - metadata.LastModifiedUtc).TotalMinutes), 0, 5);
        Assert.Null(await fixture.Storage.GetMetadataAsync($"posts/{Guid.NewGuid():N}"));
    }

    [Fact]
    public async Task SignedUrlsRequireExistingObjectsAndRejectBadOrExpiredSignatures()
    {
        using var fixture = new FakeR2();
        var key = await fixture.UploadAsync("signed");
        var signed = await fixture.Storage.CreateSignedUrlAsync(key, new Uri("https://ignored.example"));
        var (expiry, token) = Parse(signed.Url);

        await Assert.ThrowsAsync<FileNotFoundException>(() => fixture.Storage.CreateSignedUrlAsync($"posts/{Guid.NewGuid():N}", new Uri("https://ignored.example")));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => fixture.Storage.OpenSignedReadAsync(key, expiry, token + "x"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => fixture.Storage.OpenSignedReadAsync(key, 1, token));
    }

    [Fact]
    public async Task MediaEndpointReadsPrivateR2ObjectWithMimeAndRejectsInvalidOrExpiredSignatures()
    {
        using var fixture = new FakeR2();
        var key = await fixture.UploadAsync("private image payload");
        var signed = await fixture.Storage.CreateSignedUrlAsync(key, new Uri("https://api.example"));
        var (expiry, signature) = Parse(signed.Url);
        var controller = new MediaDeliveryController(fixture.Storage);
        var objectId = key.Split('/')[1];

        var result = Assert.IsType<FileStreamResult>(await controller.Get("posts", objectId, expiry, signature, default));
        Assert.Equal("image/png", result.ContentType);
        using (var reader = new StreamReader(result.FileStream))
            Assert.Equal("private image payload", await reader.ReadToEndAsync());

        Assert.IsType<UnauthorizedResult>(await controller.Get("posts", objectId, expiry, signature + "x", default));
        Assert.IsType<UnauthorizedResult>(await controller.Get("posts", objectId, 1, signature, default));
        var missingKey = $"posts/{Guid.NewGuid():N}";
        var missingSignature = Sign(missingKey, expiry);
        Assert.IsType<NotFoundResult>(await controller.Get("posts", missingKey.Split('/')[1], expiry, missingSignature, default));
    }

    [Fact]
    public async Task CancellationAndS3ErrorsArePropagated()
    {
        using var fixture = new FakeR2();
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Storage.OpenSignedReadAsync("posts/00000000000000000000000000000001", 9999999999, "token", cancelled.Token));

        fixture.Handler.FailNext = true;
        await Assert.ThrowsAnyAsync<AmazonS3Exception>(() => fixture.UploadAsync("fail"));
        fixture.Handler.FailNext = true;
        await Assert.ThrowsAnyAsync<AmazonS3Exception>(() => fixture.Storage.ExistsAsync("posts/00000000000000000000000000000001"));
    }

    [Fact]
    public async Task StorageKeyAndCategoryValidationRejectTraversalAndInvalidNames()
    {
        using var fixture = new FakeR2();
        await Assert.ThrowsAsync<ArgumentException>(() => fixture.Storage.DeleteAsync("../outside"));
        await Assert.ThrowsAsync<ArgumentException>(() => fixture.Storage.GetMetadataAsync("posts/not-a-guid"));
        using var input = new MemoryStream([1]);
        await Assert.ThrowsAsync<ArgumentException>(() => fixture.Storage.UploadAsync(new FileUploadRequest(input, "x", "application/octet-stream", 1), "../posts"));
    }

    [Fact]
    public void DependencyInjectionSelectsProviderAndValidatesItsConfiguration()
    {
        var localServices = CreateServices(new Dictionary<string, string?> { ["Storage:Provider"] = "Local", ["Storage:RootPath"] = "media" });
        Assert.Equal(typeof(LocalFileStorage), Assert.Single(localServices.Where(x => x.ServiceType == typeof(IStorageService))).ImplementationType);
        Assert.DoesNotContain(localServices, x => x.ServiceType == typeof(R2FileStorage));

        var r2Values = new Dictionary<string, string?>
        {
            ["Storage:Provider"] = "R2", ["Storage:R2:Endpoint"] = "https://account.r2.cloudflarestorage.com",
            ["Storage:R2:Bucket"] = "private-test", ["Storage:R2:AccessKeyId"] = "fake-access",
            ["Storage:R2:SecretAccessKey"] = "fake-secret", ["Storage:R2:Region"] = "auto"
        };
        var r2Services = CreateServices(r2Values);
        Assert.Equal(typeof(R2FileStorage), Assert.Single(r2Services.Where(x => x.ServiceType == typeof(IStorageService))).ImplementationType);
        using (var provider = r2Services.BuildServiceProvider())
            Assert.Equal("R2", provider.GetRequiredService<IOptions<StorageOptions>>().Value.Provider);

        var invalidProvider = new Dictionary<string, string?> { ["Storage:Provider"] = "Unknown" };
        var error = Assert.Throws<InvalidOperationException>(() => CreateServices(invalidProvider));
        Assert.Contains("Supported providers are Local and R2", error.Message);

        var missingR2 = CreateServices(new Dictionary<string, string?> { ["Storage:Provider"] = "R2" });
        using var missingProvider = missingR2.BuildServiceProvider();
        var optionsError = Assert.Throws<OptionsValidationException>(() => missingProvider.GetRequiredService<IOptions<StorageOptions>>().Value);
        Assert.Contains(optionsError.Failures, failure => failure.Contains("Storage:R2:Endpoint"));
    }

    private static ServiceCollection CreateServices(IDictionary<string, string?> values)
    {
        var all = new Dictionary<string, string?>(values)
        {
            ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=test;Username=test;Password=test",
            ["Storage:SigningKey"] = SigningKey
        };
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(new ConfigurationBuilder().AddInMemoryCollection(all).Build());
        return services;
    }

    private static (long Expiry, string Token) Parse(string url)
    {
        var query = new Uri(new Uri("https://local.invalid"), url).Query.TrimStart('?');
        var parts = query.Split('&').Select(pair => pair.Split('=', 2)).ToDictionary(pair => pair[0], pair => Uri.UnescapeDataString(pair[1]));
        return (long.Parse(parts["expires"], CultureInfo.InvariantCulture), parts["token"]);
    }

    private static string Sign(string key, long expiry)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(SigningKey));
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes($"{key}\n{expiry}"))).ToLowerInvariant();
    }

    private sealed class FakeR2 : IDisposable
    {
        private readonly AmazonS3Client _client;
        public FakeR2()
        {
            Handler = new FakeS3Handler();
            var config = new AmazonS3Config
            {
                ServiceURL = "https://account.r2.cloudflarestorage.com",
                AuthenticationRegion = "auto",
                ForcePathStyle = true,
                MaxErrorRetry = 0,
                HttpClientFactory = new FakeHttpClientFactory(Handler)
            };
            _client = new AmazonS3Client(new BasicAWSCredentials("fake-access", "fake-secret"), config);
            Storage = new R2FileStorage(Options.Create(new StorageOptions
            {
                SigningKey = SigningKey,
                SignedUrlExpirationMinutes = 15,
                R2 = new R2StorageOptions { Bucket = "private-test", Region = "auto" }
            }), NullLogger<R2FileStorage>.Instance, _client);
        }
        public FakeS3Handler Handler { get; }
        public R2FileStorage Storage { get; }
        public async Task<string> UploadAsync(string contents)
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(contents));
            return (await Storage.UploadAsync(new FileUploadRequest(stream, "data.bin", "image/png", stream.Length), "posts")).StorageKey;
        }
        public void Dispose() { Storage.Dispose(); _client.Dispose(); }
    }

    private sealed class FakeHttpClientFactory(FakeS3Handler handler) : HttpClientFactory
    {
        public override HttpClient CreateHttpClient(IClientConfig clientConfig) => new(handler, disposeHandler: false);
    }

    private sealed class FakeS3Handler : HttpMessageHandler
    {
        public ConcurrentDictionary<string, FakeObject> Objects { get; } = new(StringComparer.Ordinal);
        public bool FailNext { get; set; }
        public string LastContentSha256 { get; private set; } = string.Empty;
        public string LastAuthorization { get; private set; } = string.Empty;
        public string LastContentEncoding { get; private set; } = string.Empty;
        public string? LastTrailerHeader { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (FailNext) { FailNext = false; return Error(HttpStatusCode.InternalServerError, "InternalError"); }
            if (request.Method == HttpMethod.Put)
            {
                LastAuthorization = request.Headers.ToString() + request.Content?.Headers.ToString();
                LastContentEncoding = request.Content?.Headers.ContentEncoding.ToString() ?? string.Empty;
                LastContentSha256 = request.Headers.TryGetValues("x-amz-content-sha256", out var hashes) ? hashes.Single() : string.Empty;
                LastTrailerHeader = request.Headers.TryGetValues("x-amz-trailer", out var trailers) ? trailers.Single() : null;
            }
            var path = request.RequestUri!.AbsolutePath.Trim('/');
            var slash = path.IndexOf('/');
            var bucket = slash < 0 ? path : path[..slash];
            var key = slash < 0 ? string.Empty : Uri.UnescapeDataString(path[(slash + 1)..]);
            if (bucket != "private-test") return Error(HttpStatusCode.NotFound, "NoSuchBucket");

            if (request.Method == HttpMethod.Put)
            {
                var body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
                if (request.Content?.Headers.ContentEncoding.Contains("aws-chunked") == true) body = DecodeAwsChunked(body);
                Objects[key] = new FakeObject(body, request.Content?.Headers.ContentType?.MediaType ?? "application/octet-stream");
                return new HttpResponseMessage(HttpStatusCode.OK);
            }
            if (request.Method == HttpMethod.Delete)
            {
                Objects.TryRemove(key, out _);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
            if (!Objects.TryGetValue(key, out var item)) return Error(HttpStatusCode.NotFound, "NoSuchKey");
            if (request.Method == HttpMethod.Head)
            {
                var head = new HttpResponseMessage(HttpStatusCode.OK);
                head.Content = new ByteArrayContent([]);
                head.Content.Headers.ContentLength = item.Body.Length;
                head.Content.Headers.LastModified = DateTimeOffset.UtcNow;
                head.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(item.ContentType);
                return head;
            }
            if (request.Method == HttpMethod.Get)
            {
                var get = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(item.Body) };
                get.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(item.ContentType);
                get.Content.Headers.LastModified = DateTimeOffset.UtcNow;
                return get;
            }
            return Error(HttpStatusCode.MethodNotAllowed, "MethodNotAllowed");
        }

        private static HttpResponseMessage Error(HttpStatusCode status, string code) => new(status)
        {
            Content = new StringContent($"<Error><Code>{code}</Code><Message>fake S3 error</Message></Error>", Encoding.UTF8, "application/xml")
        };

        private static byte[] DecodeAwsChunked(byte[] input)
        {
            var output = new MemoryStream();
            var offset = 0;
            while (offset < input.Length)
            {
                var lineEnd = Array.IndexOf(input, (byte)'\r', offset);
                if (lineEnd < 0 || lineEnd + 1 >= input.Length || input[lineEnd + 1] != (byte)'\n') break;
                var header = Encoding.ASCII.GetString(input, offset, lineEnd - offset);
                var sizeText = header.Split(';', 2)[0];
                if (!int.TryParse(sizeText, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var size) || size == 0) break;
                offset = lineEnd + 2;
                output.Write(input, offset, size);
                offset += size + 2;
            }
            return output.ToArray();
        }
    }

    private sealed record FakeObject(byte[] Body, string ContentType);
}
