# Group voice call backend contract

Verified against `backend/src/SocialNetwork.Api/Controllers/GroupCallsController.cs`,
`backend/src/SocialNetwork.Api/Realtime/LiveKitProvider.cs`,
`backend/src/SocialNetwork.Api/Hubs/RealtimeHub.cs`, and the `GroupCall` entities.

- Only conversations whose type is `GROUP` are accepted. Every endpoint requires
  an authenticated user who is a current member. Nonmembers and non-groups get
  404. Direct conversations have no call endpoint.
- `POST /api/groups/{groupId}/calls` starts a call. Any current group member may
  start. A database advisory lock and unique active-call index prevent concurrent
  active calls; a duplicate returns 409. The server creates a `group-{guid}-{guid}`
  LiveKit room, records the creator as a participant, creates the room upstream,
  and returns participant access.
- `GET /api/groups/{groupId}/calls/active` returns 204 when no call is active,
  otherwise a call DTO containing `id`, `conversationId`, `createdByUserId`,
  timestamps, status and currently active participants (`userId`, `joinedAt`).
  `GET /api/groups/{groupId}/calls/{callId}` returns the call DTO, including ended
  calls.
- `POST /api/groups/{groupId}/calls/join` joins the active call and returns
  participant access. Any current group member may join. A previous participant
  record is reactivated; repeated joins do not add duplicate participant records.
  There is no separate token-only endpoint.
- `POST /api/groups/{groupId}/calls/leave` marks the caller as left. If no active
  participants remain, it ends the call. `POST /api/groups/{groupId}/calls/end`
  ends the entire active call and marks all participants left; only its creator
  or a group `OWNER`/`ADMIN` may do so. Both return 204 when no active call exists.
- Start and join responses contain `callId`, `room`, `liveKitUrl`, `token`, and
  `tokenExpiresAt`. `LiveKitProvider` reads URL, API key and API secret from
  Backend configuration and does not send credentials to the client. The
  participant JWT subject is the authenticated user's GUID. Its grant allows
  room join, audio microphone publication, subscription, and denies data
  publication and metadata updates. It expires after 15 minutes.
- Starting creates the LiveKit room through the server's Twirp `CreateRoom`
  request. Joining gets participant access for the existing room. Duplicate
  room creation is tolerated when LiveKit reports a conflict/already exists.
- SignalR events are sent to `direct_conversation:{groupId:N}`:
  `GroupCallStarted`, `GroupCallIncoming`, `GroupCallParticipantJoined`,
  `GroupCallParticipantLeft`, and `GroupCallEnded`. They are direct payloads,
  not outbox envelopes. On realtime disconnect, the backend marks a user's
  active call participants left when all of that user's SignalR connections are
  gone, ending calls with no remaining active participants. There is no separate
  LiveKit participant reconciliation or concurrency restriction on duplicate
  room connections beyond participant records and the active-call-per-group
  constraint.

The current conversation summary does not contain group roles, so the UI exposes
the end action to the call creator. Backend owners/admins remain authorized by
the endpoint but cannot be identified by this frontend response. Active-call
discovery is refreshed periodically; the existing shared SignalR connection is
not duplicated for voice calls.

## Community voice room contract

Verified against `RoomsController`, `RoomService`, `RoomResponse`,
`CommunityVoiceRoomsController`, `LiveKitProvider`, and the Community Room page.

- Existing community room routes are rooted at
  `/api/communities/{communityId}/rooms`. Room detail returns `id`,
  `communityId`, `name`, `description`, `type`, `status`, access flags and
  permissions. Supported types already include `TEXT`, `VOICE`, and
  `ANNOUNCEMENT`.
- `POST /api/communities/{communityId}/rooms/{roomId}/voice/token` requires an
  authenticated user and resolves the room via `IRoomService.GetRoomAsync`.
  This reuses the established community membership, room visibility and private
  room grant checks. Inactive rooms return 404; non-voice rooms return 400.
- The LiveKit identity/name is deterministic per room:
  `community-{communityId:N}-voice-{roomId:N}`. Participant identity is the
  authenticated user GUID. The response has `room`, `liveKitUrl`, `token`, and
  `tokenExpiresAt`; it contains no API key or secret. The existing provider
  creates/reuses the upstream LiveKit room and grants microphone publishing
  plus subscription for 15 minutes.
- There is no Community voice participant database or SignalR event contract.
  The client uses LiveKit participant/track events for the current roster and
  remote audio. Disconnecting the client from LiveKit removes its local media;
  the existing group-call persistence/events remain specific to group calls.
