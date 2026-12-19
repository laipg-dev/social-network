import type { FeedPost, FeedMedia } from '@/features/feed/types'

export type Post = FeedPost
export type PostMedia = FeedMedia

export interface CreatePostInput {
  content: string
  visibility: string
  images: File[]
  communityId?: string
}

export interface UpdatePostInput {
  content: string
  visibility: string
  images: File[]
  removeMediaIds: string[]
}

export interface PostFormInput {
  content: string
  visibility: string
  images: File[]
  removeMediaIds: string[]
  communityId?: string
}
