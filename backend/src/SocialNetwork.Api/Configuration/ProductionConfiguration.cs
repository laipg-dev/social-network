using System.Globalization;

namespace SocialNetwork.Api.Configuration;

public static class ProductionConfiguration
{
    public static string? GetRailwayUrls(string? port)
    {
        if (string.IsNullOrWhiteSpace(port)) return null;
        if (!int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed is < 1 or > 65535)
            throw new InvalidOperationException("Environment variable PORT must be an integer between 1 and 65535.");
        return $"http://0.0.0.0:{parsed}";
    }

    public static void Validate(IConfiguration configuration)
    {
        Require(configuration.GetConnectionString("DefaultConnection"), "ConnectionStrings:DefaultConnection");

        var secret = configuration["Jwt:Secret"];
        if (string.IsNullOrWhiteSpace(secret) || System.Text.Encoding.UTF8.GetByteCount(secret) < 32)
            throw new InvalidOperationException("Jwt:Secret is required and must contain at least 32 UTF-8 bytes.");
        Require(configuration["Jwt:Issuer"], "Jwt:Issuer");
        Require(configuration["Jwt:Audience"], "Jwt:Audience");
        var expiry = configuration.GetValue<int?>("Jwt:AccessTokenExpirationMinutes");
        if (expiry is null or < 1 or > 1440)
            throw new InvalidOperationException("Jwt:AccessTokenExpirationMinutes must be between 1 and 1440.");

        var origins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        if (origins.Length == 0 || origins.Any(origin => !Uri.TryCreate(origin, UriKind.Absolute, out var uri) ||
                uri.Scheme is not ("http" or "https") || uri.Host == "*" || origin.Contains('*')))
            throw new InvalidOperationException("Cors:AllowedOrigins must contain one or more explicit HTTP or HTTPS origins.");

        if (!string.Equals(configuration["Storage:Provider"], "R2", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Storage:Provider must be R2 in Production.");
        var endpoint = configuration["Storage:R2:Endpoint"];
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var endpointUri) || endpointUri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("Storage:R2:Endpoint must be a valid HTTPS URL.");
        Require(configuration["Storage:R2:Bucket"], "Storage:R2:Bucket");
        Require(configuration["Storage:R2:AccessKeyId"], "Storage:R2:AccessKeyId");
        Require(configuration["Storage:R2:SecretAccessKey"], "Storage:R2:SecretAccessKey");
        Require(configuration["Storage:R2:Region"], "Storage:R2:Region");
        var signingKey = configuration["Storage:SigningKey"];
        if (string.IsNullOrWhiteSpace(signingKey) || System.Text.Encoding.UTF8.GetByteCount(signingKey) < 32)
            throw new InvalidOperationException("Storage:SigningKey is required and must contain at least 32 UTF-8 bytes.");

        if (configuration.GetValue<bool>("Email:Enabled"))
        {
            Require(configuration["Email:ApiKey"], "Email:ApiKey");
            Require(configuration["Email:FromAddress"], "Email:FromAddress");
            var frontend = configuration["Email:FrontendBaseUrl"];
            if (!Uri.TryCreate(frontend, UriKind.Absolute, out var frontendUri) || frontendUri.Scheme != Uri.UriSchemeHttps)
                throw new InvalidOperationException("Email:FrontendBaseUrl must be a valid HTTPS URL when Email:Enabled is true.");
        }

    }

    private static void Require(string? value, string key)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new InvalidOperationException($"{key} is required.");
    }
}
