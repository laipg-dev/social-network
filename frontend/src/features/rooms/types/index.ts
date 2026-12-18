export interface Room { id: string; communityId: string; name: string; description: string | null; type: string; position: number; isPublic: boolean; status: string; memberCount: number; isRoomMember: boolean; myPermissions: string[]; createdAt: string; updatedAt: string | null }
export interface RoomMessage { id: string; roomId: string; senderId: string; content: string | null; replyToMessageId: string | null; replyToContent?: string | null; createdAt: string; updatedAt: string | null; reactions: Record<string, number>; attachmentIds: string[]; myReaction: string | null }
export interface RoomMessagePage { items: RoomMessage[]; nextCursor: string | null }
export interface RoomMember { userId: string; username: string; displayName: string | null; avatarUrl: string | null; joinedAt: string }
export interface RoomPermissionOverride { roleId: string; roleName: string; code: string; isAllowed: boolean }
