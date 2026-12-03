export interface PublicUser {
  userId: string
  username: string
  displayName: string | null
  bio: string | null
  avatarUrl: string | null
  createdAt: string
}

export interface PublicUserPage {
  items: PublicUser[]
  page: number
  pageSize: number
  totalCount: number
  totalPages: number
}
