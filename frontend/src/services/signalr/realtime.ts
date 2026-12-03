import { HubConnectionBuilder, LogLevel, type HubConnection } from '@microsoft/signalr'

export interface RealtimeCredentials {
  getAccessToken: () => string | null | Promise<string | null>
}

/** Creates a connection on demand. No connection starts until the caller explicitly starts it. */
export function createRealtimeConnection(credentials: RealtimeCredentials): HubConnection {
  const url = import.meta.env.VITE_SIGNALR_HUB_URL ?? `${import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5201'}/hubs/realtime`
  const connection = new HubConnectionBuilder()
    .withUrl(url, { accessTokenFactory: async () => (await credentials.getAccessToken()) ?? '' })
    .withAutomaticReconnect()
    .configureLogging(import.meta.env.DEV ? LogLevel.Information : LogLevel.Warning)
    .build()
  connections.add(connection)
  connection.onclose(() => connections.delete(connection))
  return connection
}

const connections = new Set<HubConnection>()
export async function disconnectRealtimeConnections() {
  await Promise.all([...connections].map(async (connection) => {
    try { await connection.stop() } finally { connections.delete(connection) }
  }))
}

export interface RealtimeHubMethods {
  subscribeResource(resourceType: 'COMMUNITY' | 'ROOM' | 'DIRECT_CONVERSATION', resourceId: string): Promise<boolean>
  unsubscribeResource(resourceType: 'COMMUNITY' | 'ROOM' | 'DIRECT_CONVERSATION', resourceId: string): Promise<void>
  revokeMyConnections(): Promise<void>
}
