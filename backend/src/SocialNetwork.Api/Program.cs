using SocialNetwork.Infrastructure;
using SocialNetwork.Api.Middleware;
using SocialNetwork.Api.Extensions;
using SocialNetwork.Api.Hubs;
using SocialNetwork.Infrastructure.Persistence.Seed;
using SocialNetwork.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using SocialNetwork.Application.Content.Posts.Interfaces;
using SocialNetwork.Application.Content.Posts.Services;
using SocialNetwork.Application.Content.Communities.Services;
using SocialNetwork.Infrastructure.Persistence.Repositories;
using SocialNetwork.Infrastructure.Authorization;
using SocialNetwork.Application.Common.Realtime;
using SocialNetwork.Application.Identity.Profile.Interfaces;
using SocialNetwork.Application.Content.Communities.Interfaces;
using SocialNetwork.Application.Content.Comments.Interfaces;
using SocialNetwork.Infrastructure.Content.Comments;
using SocialNetwork.Application.Content.Reactions.Interfaces;
using SocialNetwork.Infrastructure.Content.Reactions;
using SocialNetwork.Application.Content.Bookmarks.Interfaces;
using SocialNetwork.Infrastructure.Content.Bookmarks;
using SocialNetwork.Application.Content.Media.Interfaces;
using SocialNetwork.Infrastructure.Content.Media;
using SocialNetwork.Application.Identity.SocialGraph;
using SocialNetwork.Infrastructure.Identity;
using System.Threading.RateLimiting;
using SocialNetwork.Api.Filters;
using SocialNetwork.Application.Content.Messaging.RoomMessages;
using SocialNetwork.Infrastructure.Messaging;
using SocialNetwork.Application.Content.Messaging.DirectMessages;
using SocialNetwork.Domain.Messaging.Entities;
using SocialNetwork.Api.Realtime;
using SocialNetwork.Api.Services.Calls;
using SocialNetwork.Api.Configuration;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);

if (builder.Environment.IsProduction())
    ProductionConfiguration.Validate(builder.Configuration);

var railwayUrls = ProductionConfiguration.GetRailwayUrls(builder.Configuration["PORT"]);
if (railwayUrls is not null)
    builder.WebHost.UseUrls(railwayUrls);

builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddDebug();

// Add services to the container.

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<AvatarSignedUrlResultFilter>();
builder.Services.AddControllers(options => options.Filters.AddService<AvatarSignedUrlResultFilter>());
var authRateLimit = builder.Configuration.GetSection("RateLimiting:Authentication");
var permits = authRateLimit.GetValue("PermitLimit", 20);
var windowSeconds = authRateLimit.GetValue("WindowSeconds", 60);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth-sensitive", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permits,
            Window = TimeSpan.FromSeconds(windowSeconds),
            QueueLimit = 0,
            AutoReplenishment = true
        }));
    options.AddPolicy("report-create", context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? context.User.FindFirst("sub")?.Value ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromHours(1), QueueLimit = 0, AutoReplenishment = true }));
});
// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddSwaggerDocumentation();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddApiValidation();
builder.Services.AddJwtAuthentication(builder.Configuration);
builder.Services.AddCorsPolicy(
    builder.Configuration);
builder.Services.AddSignalR();
builder.Services.AddHttpClient();
builder.Services.AddScoped<ILiveKitProvider, LiveKitProvider>();
builder.Services.AddScoped<IVoiceSessionTokenService, VoiceSessionTokenService>();
builder.Services.AddScoped<IVoiceSessionService, VoiceSessionService>();
builder.Services.AddScoped<ICommunityVoiceModerationService, CommunityVoiceModerationService>();
builder.Services.AddScoped<IPrivateCallService, PrivateCallService>();
builder.Services.AddScoped<IGroupCallService, GroupCallService>();
builder.Services.AddScoped<
    IRealtimeNotifier,
    SignalRRealtimeNotifier>();
builder.Services.AddHostedService<RealtimeConnectionExpiryService>();
builder.Services.AddHostedService<PrivateCallExpiryService>();
builder.Services.AddScoped<IRealtimeAccessRevoker, SignalRRealtimeAccessRevoker>();
    
    builder.Services.AddScoped<IPostService, PostService>();
    builder.Services.AddScoped<ISocialGraphService, SocialGraphService>();
    builder.Services.AddScoped<ICommunityBanService, CommunityBanService>();
    builder.Services.AddScoped<IPostAccessService, PostAccessService>();
    builder.Services.AddScoped<IPostRepository, PostRepository>();
    builder.Services.AddScoped<IProfileService, ProfileService>();
    builder.Services.AddScoped<ICommentService, CommentService>();
    builder.Services.AddScoped<IPostReactionService, PostReactionService>();
    builder.Services.AddScoped<ICommentReactionService, CommentReactionService>();
    builder.Services.AddScoped<IBookmarkService, BookmarkService>();
    builder.Services.AddScoped<IPostMediaService, PostMediaService>();
    builder.Services.AddScoped<ICommunityService, CommunityService>();
    builder.Services.AddScoped<ICommunityRepository, CommunityRepository>();
    builder.Services.AddScoped<ICommunityAuthorization, CommunityAuthorizationService>();
    builder.Services.AddScoped<ICommunityMemberService, CommunityMemberService>();
    builder.Services.AddScoped<ICommunityMemberRepository, CommunityMemberRepository>();
    builder.Services.AddScoped<ICommunityRoleService, CommunityRoleService>();
    builder.Services.AddScoped<ICommunityRoleRepository, CommunityRoleRepository>();
    builder.Services.AddScoped<IPermissionCatalogService, PermissionCatalogService>();
    builder.Services.AddScoped<IPermissionCatalogRepository, PermissionCatalogRepository>();
    builder.Services.AddScoped<IRoomService, RoomService>();
    builder.Services.AddScoped<IRoomRepository, RoomRepository>();
    builder.Services.AddScoped<IRoomMemberService, RoomMemberService>();
    builder.Services.AddScoped<IRoomMemberRepository, RoomMemberRepository>();
    builder.Services.AddScoped<IRoomPermissionService, RoomPermissionService>();
    builder.Services.AddScoped<IRoomPermissionRepository, RoomPermissionRepository>();
    builder.Services.AddScoped<IRoomMessageService, RoomMessageService>();
    builder.Services.AddScoped<IDirectMessageService, DirectMessageService>();
    builder.Services.Configure<SocialNetwork.Application.Content.Messaging.DirectMessages.GroupConversationOptions>(builder.Configuration.GetSection("GroupConversations"));


var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    using var scope = app.Services.CreateScope();

    var dbContext = scope.ServiceProvider
        .GetRequiredService<AppDbContext>();

    await DatabaseSeeder.SeedAsync(dbContext);
}

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseExceptionHandler();
app.UseMiddleware<RoomMessageApiTimingMiddleware>();

// Railway terminates public HTTPS at its edge. Do not redirect using the internal HTTP
// scheme: forwarded headers are intentionally not trusted because Railway proxy IPs
// are not stable and private-network peers can connect directly.
if (!app.Environment.IsProduction())
    app.UseHttpsRedirection();

app.UseCors(CorsExtensions.PolicyName);

app.UseAuthentication();
app.UseMiddleware<SocialNetwork.Api.Authorization.AccountSuspensionMiddleware>();
app.UseAuthorization();
app.UseRateLimiter();
    
app.MapControllers();
app.MapHealthChecks("/health", new HealthCheckOptions
{
    ResultStatusCodes = { [HealthStatus.Healthy] = StatusCodes.Status200OK },
    ResponseWriter = static (context, _) => context.Response.WriteAsync("healthy")
}).AllowAnonymous();

app.MapHub<RealtimeHub>("/hubs/realtime", options => options.CloseOnAuthenticationExpiration = true);
app.Run();
