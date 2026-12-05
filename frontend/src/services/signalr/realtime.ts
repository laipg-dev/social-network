import { HubConnectionBuilder, LogLevel, type HubConnection } from '@microsoft/signalr'

export interface RealtimeCredentials {
  getAccessToken: () => string | null | Promise<string | null>
}

function getRealtimeHubUrl(): string {
  const configuredHubUrl = import.meta.env.VITE_SIGNALR_HUB_URL?.trim()
  if (configuredHubUrl) return configuredHubUrl
  const configuredApiBaseUrl = import.meta.env.VITE_API_BASE_URL?.trim()
  const apiBaseUrl = configuredApiBaseUrl || (import.meta.env.DEV ? 'http://localhost:5201' : '')
  if (!apiBaseUrl) {
    throw new Error('VITE_API_BASE_URL must be configured to create the production SignalR connection.')
  }
  return `${apiBaseUrl.replace(/\/+$/, '')}/hubs/realtime`
}

/** Creates a connection on demand. No connection starts until the caller explicitly starts it. */
export function createRealtimeConnection(credentials: RealtimeCredentials): HubConnection {
  const url = getRealtimeHubUrl()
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
