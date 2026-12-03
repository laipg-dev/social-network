import type { Room, RoomOptions } from 'livekit-client'
import { Room as LiveKitRoom } from 'livekit-client'

/** Credentials are expected from an authenticated backend response; no secrets belong in Vite env. */
export interface LiveKitAccess {
  liveKitUrl: string
  token: string
  tokenExpiresAt: string
}

export interface LiveKitRoomFactory {
  create(options?: RoomOptions): Room
}

export const liveKitRoomFactory: LiveKitRoomFactory = {
  create: (options) => new LiveKitRoom(options),
}
