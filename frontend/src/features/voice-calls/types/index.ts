export interface VoiceCallParticipant { userId: string; joinedAt: string }
export interface ActiveVoiceCall {
  id: string
  conversationId: string
  createdByUserId: string
  startedAt: string
  endedAt: string | null
  status: 'ACTIVE' | 'ENDED' | string
  participants: VoiceCallParticipant[]
}
export interface VoiceCallAccess {
  callId?: string | null
  room: string
  liveKitUrl: string
  token: string
  tokenExpiresAt: string
  sessionId: string
  version: number
  leaseExpiresAt: string
}
