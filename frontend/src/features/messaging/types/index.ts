export interface ConversationSummary { id: string; otherUserId: string; otherUsername: string; lastMessage: string | null; lastMessageAt: string | null; unreadCount: number; type: 'DIRECT' | 'GROUP' | string; name: string | null; memberCount: number; otherDisplayName?: string | null }
export interface DirectMessage { id: string; conversationId: string; senderId: string; senderUsername: string; senderName?: string | null; content: string | null; createdAt: string; updatedAt: string | null; deletedAt: string | null }
export interface DirectMessagePage { items: DirectMessage[]; nextCursor: string | null }
export interface GroupMember { userId: string; username: string; displayName: string | null; role: string; joinedAt: string }
export interface GroupConversation { id: string; name: string; ownerId: string; createdAt: string; members: GroupMember[] }
