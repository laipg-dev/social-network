export interface Community {
  id: string
  name: string
  slug: string
  description: string | null
  avatarUrl: string | null
  coverUrl: string | null
  isPublic: boolean
  status: string
  ownerId: string
  ownerUsername: string
  ownerDisplayName: string | null
  ownerAvatarUrl: string | null
  memberCount: number
  myMembershipStatus: string | null
  myRoles: { id: string; name: string; position: number }[]
  myPermissions: string[]
  createdAt: string
  updatedAt: string | null
}

export interface CommunityMember {
  userId: string
  username: string
  displayName: string | null
  avatarUrl: string | null
  status: string
  requestedAt: string | null
  joinedAt: string | null
  leftAt: string | null
  roles: { id: string; name: string; position: number }[]
}

export interface CommunityPage {
  items: Community[]
  page: number
  pageSize: number
  totalCount: number
  totalPages: number
}

export interface CommunityMemberPage { items: CommunityMember[]; page: number; pageSize: number; totalCount: number; totalPages: number }
export interface CommunityPermission { id: string; code: string; description: string | null }
export interface CommunityRole { id: string; name: string; position: number; isDefault: boolean; memberCount: number; permissions: CommunityPermission[] }
export interface CommunityRoleInput { name: string; position: number }
export interface CommunityRolePositionItem { roleId: string; position: number }
export interface CommunityForm { name: string; description: string; isPublic: boolean; avatarUrl: string; coverUrl: string }
export interface CommunityBan { id: string; communityId: string; userId: string; username: string; displayName: string | null; bannedById: string; reason: string | null; createdAt: string; expiresAt: string | null }
export interface CommunityBanPage { items: CommunityBan[]; page: number; pageSize: number; totalCount: number; totalPages: number }
