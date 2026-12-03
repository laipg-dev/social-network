# Social Network frontend

React 19, TypeScript, Vite, and Tailwind CSS frontend foundation for the Social Network application.

## Start locally

```sh
npm install
Copy-Item .env.example .env.local
npm run dev
```

The Vite server listens on `http://localhost:3000`. The backend's local HTTP profile listens on `http://localhost:5201`; the development CORS configuration already allows the frontend origin.

## Checks

```sh
npm run typecheck
npm run lint
npm run build
```

## Architecture

- `src/app` owns router and global providers.
- `src/layouts` composes route-level shells.
- `src/components/ui`, `common`, `navigation`, and `feedback` contain shared presentation primitives.
- `src/features` owns domain modules; the initial `feed` page is a shell demonstration only.
- `src/services/api` owns Axios configuration and normalized backend errors.
- `src/services/signalr` and `src/services/livekit` define explicit integration boundaries; they do not connect automatically.

## Backend integration decisions

Configure `VITE_API_BASE_URL` in `.env.local` (defaults to `http://localhost:5201`). The inspected backend uses JWT bearer authorization and returns errors with `status`, `code`, `message`, optional `errors`, and `traceId`. It maps SignalR at `/hubs/realtime`; the hub accepts bearer access tokens through SignalR's `accessTokenFactory`, and exposes `SubscribeResource`, `UnsubscribeResource`, and `RevokeMyConnections`. The authentication feature must own token issuance, storage, refresh, and unauthorized recovery and supply the API and realtime credential providers. Do not place the LiveKit API secret in frontend environment variables; participant access is issued by the backend.

This task intentionally provides no auth or feature workflows, live connections, or generated user data. React Hook Form and Zod are installed for feature-owned forms; feature schemas should remain with those features.
