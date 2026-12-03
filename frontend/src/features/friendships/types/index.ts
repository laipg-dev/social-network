import type { PublicUserPage } from '@/features/users/types'

export type FriendshipStatus = 'NONE' | 'REQUEST_SENT' | 'REQUEST_RECEIVED' | 'FRIENDS'

export interface FriendshipStatusResponse { status: FriendshipStatus }
export interface FriendRequest { id: string; senderId: string; receiverId: string; status: string; createdAt: string }
export interface FriendRequestPage { items: FriendRequest[]; page: number; pageSize: number; totalCount: number; totalPages: number }
export type FriendPage = PublicUserPage
