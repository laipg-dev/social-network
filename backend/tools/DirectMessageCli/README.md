# Direct message CLI test client

This developer utility connects two terminal sessions to the existing API. It uses only the current direct messaging REST API and `/hubs/realtime`; it does not seed users, change the database, or save credentials. Requires .NET 8 SDK.

## Start the API

From the repository root, in one terminal:

```powershell
cd backend
.\run-dev.ps1
```

The script uses the existing `backend/.env` and runs the API at `http://localhost:5201`. It does not run migrations. Ensure the API's configured database is already available and current.

## Start each client

Open two more terminals at the repository root and run:

```powershell
dotnet run --project backend/tools/DirectMessageCli/DirectMessageCli.csproj -- http://localhost:5201
```

At each prompt, paste that user's existing JWT access token. Input is hidden and the token is not printed. Alternatively type `login`, then enter the account email and password; this calls the existing `POST /api/auth/login` and keeps the returned token in memory. Login returns `accessToken`, `userId`, `email`, `username`, `displayName`, and `refreshToken`.

For HTTPS with the local ASP.NET development certificate, trust that certificate in the OS/browser when possible. If that is unavailable, the explicitly opt-in, localhost-only workaround is:

```powershell
dotnet run --project backend/tools/DirectMessageCli/DirectMessageCli.csproj -- https://localhost:7059 --trust-local-dev-cert
```

That flag permits an untrusted certificate only for loopback HTTPS requests in this client process. Never use it for a non-local host. Plain HTTP at port 5201 is the simpler local option.

## Two-user exchange

In both clients, run `me` to see each account's `UserId` and confirm auth. From Terminal A, create/retrieve the pair conversation using User B's ID:

```text
create <User-B-UserId>
```

The command selects the returned conversation and subscribes A to it. In Terminal B, select the same conversation ID printed by A:

```text
use <conversationId>
```

Both clients must show `[SignalR] connected` and the subscription must be accepted. Now send from A:

```text
send Hello from A
```

B should print `[SignalR] DirectMessageCreated` with the message ID, conversation, sender and content without running history. Reply from B with `send Hello from B`; A should receive the corresponding event. `history` on both clients retrieves REST history (up to 100 items; default 50). If `nextCursor` is non-null, pass it to `history 50 <nextCursor>` for the next page. `conversations` shows unread counts. Use `read` in B and `conversations` again to see updated unread state. To test edits and deletion, copy a message ID from `send` or `history`, then use `edit <messageId> Replacement text` or `delete <messageId>`. The other subscribed client receives `DirectMessageUpdated` or `DirectMessageDeleted`; `history` confirms the persisted state. `status` shows API URL, SignalR state, and selected conversation. `exit` closes the client.

Successful `send`/`history` responses prove REST delivery only. Realtime delivery is demonstrated only when the other terminal actually prints the event. The client reconnects automatically and re-subscribes to the selected conversation after reconnect.

## Discovered backend contracts

- Auth: `POST /api/auth/login`, JSON `{ "email": "...", "password": "..." }`; JWT REST auth is `Authorization: Bearer <token>`.
- Current user: `GET /api/profile`.
- Conversation create/retrieve: `POST /api/direct-messages/conversations/{otherUserId}`, response `{ "conversationId": "..." }`.
- List: `GET /api/direct-messages/conversations`; conversation: `GET /api/direct-messages/conversations/{id}`.
- History: `GET /api/direct-messages/conversations/{id}/messages?limit=50&before=<cursor>`; response `{ "items": [...], "nextCursor": ... }`.
- Send: `POST /api/direct-messages/conversations/{id}/messages`, `{ "content": "..." }`.
- Edit/delete: `PUT /api/direct-messages/messages/{messageId}` with `{ "content": "..." }`; `DELETE /api/direct-messages/messages/{messageId}`.
- Read: `PUT /api/direct-messages/conversations/{id}/read`.
- Hub: `/hubs/realtime`; JWT query token is supplied as `access_token` by SignalR negotiation. Subscribe by invoking `SubscribeResource("DIRECT_CONVERSATION", conversationId)`.
- Direct events: `DirectMessageCreated`, `DirectMessageUpdated`, `DirectMessageDeleted`, `DirectReadStateUpdated`. Each SignalR callback receives an envelope with `event.payload`, whose direct-message fields are `conversationId`, `messageId`, `senderId`, and `content` (null for deletion/read events).

No users are created by this utility. Use two existing accounts with access to the running environment.
