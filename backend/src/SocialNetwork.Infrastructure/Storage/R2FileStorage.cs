using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SocialNetwork.Application.Common.Storage;

namespace SocialNetwork.Infrastructure.Storage;

/// <summary>Private Cloudflare R2 object storage with application-signed media reads.</summary>
public sealed class R2FileStorage : IStorageService, IDisposable
{
    private static readonly Regex CategoryPattern = new("^[a-z0-9-]{1,32}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private readonly IAmazonS3 _client;
    private readonly bool _ownsClient;
    private readonly StorageOptions _options;
    private readonly string _bucket;
    private readonly ILogger<R2FileStorage> _logger;

    public R2FileStorage(IOptions<StorageOptions> options, ILogger<R2FileStorage> logger)
        : this(options, logger, CreateClient(options.Value), ownsClient: true) { }

    // Allows tests to provide a fake S3 client without contacting Cloudflare.
    public R2FileStorage(IOptions<StorageOptions> options, ILogger<R2FileStorage> logger, IAmazonS3 client)
        : this(options, logger, client, ownsClient: false) { }

    private R2FileStorage(IOptions<StorageOptions> options, ILogger<R2FileStorage> logger, IAmazonS3 client, bool ownsClient)
    {
        _options = options.Value;
        _logger = logger;
        _client = client;
        _ownsClient = ownsClient;
        _bucket = _options.R2.Bucket;
        ValidateOptions(_options);
    }

    public async Task<StoredFile> UploadAsync(FileUploadRequest file, string category, CancellationToken cancellationToken = default)
    {
        ValidateCategory(category);
        if (file is null || file.Length < 0 || file.Content is null || !file.Content.CanRead)
            throw new ArgumentException("A readable file stream and non-negative length are required.", nameof(file));
        var key = $"{category}/{Guid.NewGuid():N}";
        try
        {
            await _client.PutObjectAsync(new PutObjectRequest
            {
                BucketName = _bucket,
                Key = key,
                InputStream = file.Content,
                ContentType = file.ContentType,
                AutoCloseStream = false,
                // R2 does not implement AWS streaming payload signing with checksum trailers.
                // The request remains SigV4 authenticated and uses HTTPS; only the body checksum
                // signature is omitted for this upload request.
                DisablePayloadSigning = true,
                DisableDefaultChecksumValidation = true,
                UseChunkEncoding = false,
                Headers = { ContentLength = file.Length }
            }, cancellationToken).ConfigureAwait(false);
            return new StoredFile(key);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "R2 upload failed for object {StorageKey}", key);
            throw;
        }
    }

    public async Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        ValidateStorageKey(storageKey);
        await _client.DeleteObjectAsync(new DeleteObjectRequest { BucketName = _bucket, Key = storageKey }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> ExistsAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        ValidateStorageKey(storageKey);
        try
        {
            await _client.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = _bucket, Key = storageKey }, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound || ex.ErrorCode is "NoSuchKey" or "NotFound")
        {
            return false;
        }
    }

    public async Task<StorageObjectMetadata?> GetMetadataAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        ValidateStorageKey(storageKey);
        try
        {
            var result = await _client.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = _bucket, Key = storageKey }, cancellationToken).ConfigureAwait(false);
            return new StorageObjectMetadata(storageKey, result.ContentLength, result.LastModified.ToUniversalTime(), result.Headers.ContentType);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound || ex.ErrorCode is "NoSuchKey" or "NotFound")
        {
            return null;
        }
    }

    public async Task<SignedStorageUrl> CreateSignedUrlAsync(string storageKey, Uri requestBaseUri, CancellationToken cancellationToken = default)
    {
        ValidateStorageKey(storageKey);
        if (!await ExistsAsync(storageKey, cancellationToken).ConfigureAwait(false)) throw new FileNotFoundException("Stored object was not found.");
        var expiry = DateTimeOffset.UtcNow.AddMinutes(_options.SignedUrlExpirationMinutes).ToUnixTimeSeconds();
        var parts = storageKey.Split('/');
        var url = $"/api/media/{Uri.EscapeDataString(parts[0])}/{parts[1]}?expires={expiry}&token={Uri.EscapeDataString(Sign(storageKey, expiry))}";
        return new SignedStorageUrl(url, DateTimeOffset.FromUnixTimeSeconds(expiry).UtcDateTime);
    }

    public async Task<Stream> OpenSignedReadAsync(string storageKey, long expiresAt, string signature, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateStorageKey(storageKey);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (expiresAt <= now || expiresAt > DateTimeOffset.UtcNow.AddMinutes(_options.SignedUrlExpirationMinutes + 1).ToUnixTimeSeconds())
            throw new UnauthorizedAccessException("Signed media URL is expired or invalid.");
        var expected = Encoding.ASCII.GetBytes(Sign(storageKey, expiresAt));
        var supplied = Encoding.ASCII.GetBytes(signature ?? string.Empty);
        if (expected.Length != supplied.Length || !CryptographicOperations.FixedTimeEquals(expected, supplied))
            throw new UnauthorizedAccessException("Signed media URL is expired or invalid.");
        try
        {
            var response = await _client.GetObjectAsync(new GetObjectRequest { BucketName = _bucket, Key = storageKey }, cancellationToken).ConfigureAwait(false);
            return new ResponseStream(response);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound || ex.ErrorCode is "NoSuchKey" or "NotFound")
        {
            throw new FileNotFoundException("Stored object was not found.", ex);
        }
    }

    private string Sign(string key, long expiry)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(_options.SigningKey));
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes($"{key}\n{expiry}"))).ToLowerInvariant();
    }

    private static void ValidateCategory(string category)
    {
        if (string.IsNullOrWhiteSpace(category) || !CategoryPattern.IsMatch(category))
            throw new ArgumentException("Storage category must be a lowercase logical name.", nameof(category));
    }

    private static void ValidateStorageKey(string storageKey)
    {
        if (string.IsNullOrWhiteSpace(storageKey)) throw new ArgumentException("Storage key is required.", nameof(storageKey));
        var parts = storageKey.Split('/');
        if (parts.Length != 2 || !CategoryPattern.IsMatch(parts[0]) || !Guid.TryParseExact(parts[1], "N", out _))
            throw new ArgumentException("Storage key is invalid.", nameof(storageKey));
    }

    private static void ValidateOptions(StorageOptions options)
    {
        if (options.SignedUrlExpirationMinutes is < 1 or > 1440) throw new InvalidOperationException("Storage:SignedUrlExpirationMinutes must be between 1 and 1440.");
        if (Encoding.UTF8.GetByteCount(options.SigningKey ?? string.Empty) < 32) throw new InvalidOperationException("Storage:SigningKey must contain at least 32 UTF-8 bytes.");
        if (string.IsNullOrWhiteSpace(options.R2.Bucket)) throw new InvalidOperationException("Storage:R2:Bucket is required.");
    }

    private static IAmazonS3 CreateClient(StorageOptions options)
    {
        ValidateOptions(options);
        var endpoint = options.R2.Endpoint;
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("Storage:R2:Endpoint must be a valid HTTPS Cloudflare R2 S3 endpoint.");
        if (string.IsNullOrWhiteSpace(options.R2.AccessKeyId) || string.IsNullOrWhiteSpace(options.R2.SecretAccessKey))
            throw new InvalidOperationException("Storage:R2:AccessKeyId and Storage:R2:SecretAccessKey are required.");
        var config = new AmazonS3Config
        {
            ServiceURL = uri.ToString().TrimEnd('/'),
            AuthenticationRegion = string.IsNullOrWhiteSpace(options.R2.Region) ? "auto" : options.R2.Region,
            ForcePathStyle = true,
            RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED
        };
        return new AmazonS3Client(new BasicAWSCredentials(options.R2.AccessKeyId, options.R2.SecretAccessKey), config);
    }

    public void Dispose() { if (_ownsClient) _client.Dispose(); }

    private sealed class ResponseStream(GetObjectResponse response) : Stream
    {
        public override bool CanRead => response.ResponseStream.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => response.ResponseStream.Length;
        public override long Position { get => response.ResponseStream.Position; set => throw new NotSupportedException(); }
        public override void Flush() => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => response.ResponseStream.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => response.ResponseStream.ReadAsync(buffer, cancellationToken);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => response.ResponseStream.ReadAsync(buffer, offset, count, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) response.Dispose(); base.Dispose(disposing); }
        public override ValueTask DisposeAsync() { response.Dispose(); GC.SuppressFinalize(this); return ValueTask.CompletedTask; }
    }
}
