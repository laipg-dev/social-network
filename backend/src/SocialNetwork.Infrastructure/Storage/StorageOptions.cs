namespace SocialNetwork.Infrastructure.Storage;

public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    public string Provider { get; init; } = "Local";
    public string RootPath { get; init; } = "private-storage";
    public int SignedUrlExpirationMinutes { get; init; } = 15;
    public string SigningKey { get; init; } = string.Empty;
    public R2StorageOptions R2 { get; init; } = new();
}

public sealed class R2StorageOptions
{
    public string Endpoint { get; init; } = string.Empty;
    public string Bucket { get; init; } = string.Empty;
    public string AccessKeyId { get; init; } = string.Empty;
    public string SecretAccessKey { get; init; } = string.Empty;
    public string Region { get; init; } = "auto";
}
