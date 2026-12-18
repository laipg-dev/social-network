using Microsoft.EntityFrameworkCore;
using SocialNetwork.Api.Realtime;
using SocialNetwork.Application.Common.Exceptions;
using SocialNetwork.Application.Content.Communities.Interfaces;
using SocialNetwork.Domain.Communities.Enums;
using SocialNetwork.Infrastructure.Persistence;

namespace SocialNetwork.Api.Services.Calls;

public sealed class CommunityVoiceModerationService(
    AppDbContext db,
    ICommunityAuthorization authorization,
    ILiveKitProvider liveKit) : ICommunityVoiceModerationService
{
    public Task MuteMemberAsync(
        Guid communityId,
        Guid roomId,
        Guid moderatorUserId,
        Guid targetUserId,
        CancellationToken cancellationToken) =>
        ModerateMemberAsync(
            communityId,
            roomId,
            moderatorUserId,
            targetUserId,
            CommunityPermissions.CallMuteMember,
            mute: true,
            cancellationToken);

    public Task RemoveMemberAsync(
        Guid communityId,
        Guid roomId,
        Guid moderatorUserId,
        Guid targetUserId,
        CancellationToken cancellationToken) =>
        ModerateMemberAsync(
            communityId,
            roomId,
            moderatorUserId,
            targetUserId,
            CommunityPermissions.CallRemoveMember,
            mute: false,
            cancellationToken);

    private async Task ModerateMemberAsync(
        Guid communityId,
        Guid roomId,
        Guid moderatorUserId,
        Guid targetUserId,
        string requiredPermission,
        bool mute,
        CancellationToken cancellationToken)
    {
        if (moderatorUserId == targetUserId)
        {
            throw new BusinessRuleException("Voice moderators cannot target themselves.");
        }

        var roomExists = await db.Rooms.AsNoTracking().AnyAsync(
            room => room.Id == roomId
                && room.CommunityId == communityId
                && room.Type == RoomType.Voice
                && room.Status == RoomStatus.Active,
            cancellationToken);
        if (!roomExists)
        {
            throw new NotFoundException("Voice room", roomId);
        }

        await authorization.RequireRoomPermissionAsync(
            roomId,
            moderatorUserId,
            requiredPermission,
            cancellationToken);

        var now = DateTime.UtcNow;
        var sessions = await db.VoiceSessions
            .AsNoTracking()
            .Where(session => session.SessionType == "COMMUNITY"
                && session.ResourceId == roomId
                && session.Status == "ACTIVE"
                && session.LeaseExpiresAt > now
                && session.UserId == targetUserId)
            .ToListAsync(cancellationToken);
        if (sessions.Count == 0)
        {
            throw new NotFoundException("Voice participant", targetUserId);
        }

        foreach (var session in sessions)
        {
            var verified = mute
                ? await liveKit.SetParticipantAudioMutedAndVerifyAsync(
                    targetUserId,
                    session.LiveKitRoomName,
                    session.ParticipantIdentity,
                    true,
                    cancellationToken)
                : await liveKit.RemoveParticipantAndVerifyAsync(
                    targetUserId,
                    session.LiveKitRoomName,
                    session.ParticipantIdentity,
                    cancellationToken);

            if (!verified)
            {
                throw new ConflictException(
                    mute
                        ? "The member's microphone mute state could not be verified."
                        : "The member could not be removed from the voice room.");
            }
        }
    }
}
