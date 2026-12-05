using Microsoft.Extensions.Configuration;
using SocialNetwork.Api.Configuration;
using Xunit;

namespace SocialNetwork.Tests;

public sealed class ProductionConfigurationTests
{
    [Theory]
    [InlineData("4567", "http://0.0.0.0:4567")]
    [InlineData(null, null)]
    [InlineData("", null)]
    public void RailwayUrls_UsesPortWhenProvided(string? port, string? expected) =>
        Assert.Equal(expected, ProductionConfiguration.GetRailwayUrls(port));

    [Theory]
    [InlineData("0")]
    [InlineData("65536")]
    [InlineData("abc")]
    public void RailwayUrls_RejectsInvalidPort(string port) =>
        Assert.Throws<InvalidOperationException>(() => ProductionConfiguration.GetRailwayUrls(port));

    [Fact]
    public void ProductionValidation_AcceptsCompleteConfigurationWithEmailDisabled()
    {
        var config = Configuration(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = "configured",
            ["Jwt:Secret"] = new string('x', 40),
            ["Jwt:Issuer"] = "issuer",
            ["Jwt:Audience"] = "audience",
            ["Jwt:AccessTokenExpirationMinutes"] = "60",
            ["Cors:AllowedOrigins:0"] = "https://frontend.example",
            ["Storage:Provider"] = "R2",
            ["Storage:R2:Endpoint"] = "https://account.r2.cloudflarestorage.com",
            ["Storage:R2:Bucket"] = "bucket",
            ["Storage:R2:AccessKeyId"] = "access",
            ["Storage:R2:SecretAccessKey"] = "secret",
            ["Storage:R2:Region"] = "auto",
            ["Storage:SigningKey"] = new string('s', 40),
            ["Email:Enabled"] = "false"
        });

        ProductionConfiguration.Validate(config);
    }

    [Fact]
    public void ProductionValidation_RejectsLocalStorage()
    {
        var config = Configuration(ValidValues(("Storage:Provider", "Local")));
        var exception = Assert.Throws<InvalidOperationException>(() => ProductionConfiguration.Validate(config));
        Assert.Contains("Storage:Provider", exception.Message);
    }

    [Fact]
    public void ProductionValidation_RejectsMissingJwtSecretWithoutEchoingSecret()
    {
        var config = Configuration(ValidValues(("Jwt:Secret", "")));
        var exception = Assert.Throws<InvalidOperationException>(() => ProductionConfiguration.Validate(config));
        Assert.Contains("Jwt:Secret", exception.Message);
        Assert.DoesNotContain("secret-value", exception.Message);
    }

    [Theory]
    [InlineData("Jwt:Issuer", "")]
    [InlineData("Jwt:Audience", "")]
    [InlineData("Jwt:AccessTokenExpirationMinutes", "0")]
    [InlineData("Jwt:AccessTokenExpirationMinutes", "1441")]
    [InlineData("Cors:AllowedOrigins:0", "*")]
    [InlineData("Cors:AllowedOrigins:0", "https://*.example")]
    public void ProductionValidation_RejectsInvalidJwtAndCorsValues(string key, string value)
    {
        var config = Configuration(ValidValues((key, value)));
        var exception = Assert.Throws<InvalidOperationException>(() => ProductionConfiguration.Validate(config));
        Assert.Contains(key.Split(':')[0], exception.Message);
    }

    [Fact]
    public void ProductionValidation_RequiresEmailConfigurationOnlyWhenEnabled()
    {
        var config = Configuration(ValidValues(("Email:Enabled", "true")));
        var exception = Assert.Throws<InvalidOperationException>(() => ProductionConfiguration.Validate(config));
        Assert.Contains("Email:ApiKey", exception.Message);
    }

    private static Dictionary<string, string?> ValidValues(params (string Key, string? Value)[] overrides)
    {
        var values = new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = "configured",
            ["Jwt:Secret"] = new string('x', 40),
            ["Jwt:Issuer"] = "issuer",
            ["Jwt:Audience"] = "audience",
            ["Jwt:AccessTokenExpirationMinutes"] = "60",
            ["Cors:AllowedOrigins:0"] = "https://frontend.example",
            ["Storage:Provider"] = "R2",
            ["Storage:R2:Endpoint"] = "https://account.r2.cloudflarestorage.com",
            ["Storage:R2:Bucket"] = "bucket",
            ["Storage:R2:AccessKeyId"] = "access",
            ["Storage:R2:SecretAccessKey"] = "secret",
            ["Storage:R2:Region"] = "auto",
            ["Storage:SigningKey"] = new string('s', 40),
            ["Email:Enabled"] = "false"
        };
        foreach (var (key, value) in overrides) values[key] = value;
        return values;
    }

    private static IConfiguration Configuration(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();
}
