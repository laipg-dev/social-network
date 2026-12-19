using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SocialNetwork.Infrastructure.Persistence;
using SocialNetwork.Application.Common.Interfaces;
using SocialNetwork.Infrastructure.Authentication;
using SocialNetwork.Application.Common.Storage;
using SocialNetwork.Infrastructure.Storage;
using SocialNetwork.Application.Identity.Auth.Interfaces;
using SocialNetwork.Application.Common.Email;
using SocialNetwork.Infrastructure.Email;
using SocialNetwork.Application.Common.Realtime;
using SocialNetwork.Infrastructure.Realtime;
using SocialNetwork.Application.Notifications;
using SocialNetwork.Infrastructure.Notifications;
using SocialNetwork.Application.Content.Messaging.RoomMessages;
using SocialNetwork.Infrastructure.Messaging.Ai;

namespace SocialNetwork.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString =
            configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException(
                "Connection string 'DefaultConnection' not found.");

        services.AddSingleton<RoomMessageDbCommandInterceptor>();
        services.AddSingleton<RoomMessageDbConnectionInterceptor>();
        services.AddDbContext<AppDbContext>((serviceProvider, options) =>
        {
            options.UseNpgsql(connectionString);
            options.AddInterceptors(
                serviceProvider.GetRequiredService<RoomMessageDbCommandInterceptor>(),
                serviceProvider.GetRequiredService<RoomMessageDbConnectionInterceptor>());
        });
    
        services.AddSingleton<IJwtTokenGenerator, JwtTokenGenerator>();
        
        var storageProvider = configuration[$"{StorageOptions.SectionName}:Provider"] ?? "Local";
        if (!storageProvider.Equals("Local", StringComparison.OrdinalIgnoreCase) && !storageProvider.Equals("R2", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Storage:Provider '{storageProvider}' is invalid. Supported providers are Local and R2.");

        var storageOptions = services.AddOptions<StorageOptions>()
            .Bind(configuration.GetSection(StorageOptions.SectionName))
            .Validate(x => x.SignedUrlExpirationMinutes is >= 1 and <= 1440, "Storage:SignedUrlExpirationMinutes must be between 1 and 1440.")
            .Validate(x => System.Text.Encoding.UTF8.GetByteCount(x.SigningKey ?? string.Empty) >= 32, "Storage:SigningKey must contain at least 32 UTF-8 bytes.")
            .Validate(x => x.Provider.Equals("Local", StringComparison.OrdinalIgnoreCase) || x.Provider.Equals("R2", StringComparison.OrdinalIgnoreCase), "Storage:Provider must be Local or R2.");
        if (storageProvider.Equals("Local", StringComparison.OrdinalIgnoreCase))
            storageOptions.Validate(x => !string.IsNullOrWhiteSpace(x.RootPath), "Storage:RootPath is required when Storage:Provider is Local.");
        else
            storageOptions.Validate(x => Uri.TryCreate(x.R2.Endpoint, UriKind.Absolute, out var endpoint) && endpoint.Scheme == Uri.UriSchemeHttps, "Storage:R2:Endpoint must be a valid HTTPS URL.")
                .Validate(x => !string.IsNullOrWhiteSpace(x.R2.Bucket), "Storage:R2:Bucket is required.")
                .Validate(x => !string.IsNullOrWhiteSpace(x.R2.AccessKeyId), "Storage:R2:AccessKeyId is required.")
                .Validate(x => !string.IsNullOrWhiteSpace(x.R2.SecretAccessKey), "Storage:R2:SecretAccessKey is required.")
                .Validate(x => !string.IsNullOrWhiteSpace(x.R2.Region), "Storage:R2:Region is required.");
        storageOptions.ValidateOnStart();
        services.AddOptions<EmailOptions>()
            .Bind(configuration.GetSection(EmailOptions.SectionName))
            .Validate(x => !x.Enabled || (!string.IsNullOrWhiteSpace(x.ApiKey) &&
                !string.IsNullOrWhiteSpace(x.FromAddress) &&
                Uri.TryCreate(x.FrontendBaseUrl, UriKind.Absolute, out var frontend) && frontend.Scheme == Uri.UriSchemeHttps),
                "Email:ApiKey, Email:FromAddress, and an HTTPS Email:FrontendBaseUrl are required when Email:Enabled is true.")
            .ValidateOnStart();
        services.AddHttpClient<IEmailSender, BrevoEmailSender>(client =>
        {
            client.BaseAddress = new Uri("https://api.brevo.com/");
        });
        if (storageProvider.Equals("Local", StringComparison.OrdinalIgnoreCase))
            services.AddScoped<IStorageService, LocalFileStorage>();
        else
            services.AddScoped<IStorageService, R2FileStorage>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddSingleton<IRealtimeConnectionRegistry, InMemoryRealtimeConnectionRegistry>();
        services.AddScoped<IPresenceService, PresenceService>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<IRealtimeSubscriptionAuthorization, RealtimeSubscriptionAuthorization>();
        services.AddScoped<IRealtimeCoordinator, RealtimeCoordinator>();
        services.AddScoped<IRealtimeEventPublisher, RealtimeEventPublisher>();
        services.AddHostedService<RealtimeOutboxDispatcher>();
        services.AddSingleton<AiSecretaryQueue>();
        services.AddSingleton<IAiSecretaryQueue>(sp => sp.GetRequiredService<AiSecretaryQueue>());
        services.AddScoped<IAiSecretaryService, GeminiAiSecretaryService>();
        services.AddHttpClient("Gemini", client =>
        {
            client.BaseAddress = new Uri("https://generativelanguage.googleapis.com");
            client.Timeout = TimeSpan.FromSeconds(20);
        });
        services.AddHostedService<AiSecretaryWorker>();
        return services;
    }
}
