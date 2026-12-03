export interface FeedPost {
  id: string
  content: string | null
  visibility: string
  createdAt: string
  updatedAt: string | null
  authorId: string
  authorUsername: string | null
  authorDisplayName: string | null
  authorAvatarUrl: string | null
  communityId: string | null
  status: string
  media?: FeedMedia[]
}

export interface FeedMedia {
  id: string
  postId: string
  url: string | null
  expiresAtUtc: string | null
  mediaType: string
  position: number
  createdAt: string
}

export interface FeedPage {
  items: FeedPost[]
  page: number
  pageSize: number
  totalCount: number
  totalPages: number
}
