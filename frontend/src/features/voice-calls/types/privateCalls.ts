export type PrivateCallStatus = 'RINGING' | 'CONNECTING' | 'CONNECTED' | 'REJECTED' | 'CANCELLED' | 'ENDED' | 'MISSED' | 'FAILED'
export interface PrivateCall {
  callId: string; conversationId: string; callerId: string; calleeId: string; status: PrivateCallStatus
  createdAt: string; expiresAt: string; connectedAt?: string | null; endedAt?: string | null
  otherUser: { id: string; username: string; displayName?: string | null; avatarUrl?: string | null }
}
export interface PrivateCallAccess { callId: string; room: string; liveKitUrl: string; token: string; tokenExpiresAt: string; sessionId: string; version: number; leaseExpiresAt: string }
