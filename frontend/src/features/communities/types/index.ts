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
  myRoles: { id: string; name: string }[]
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
  roles: { id: string; name: string }[]
}

export interface CommunityPage {
  items: Community[]
  page: number
  pageSize: number
  totalCount: number
  totalPages: number
}

export interface CommunityMemberPage { items: CommunityMember[]; page: number; pageSize: number; totalCount: number; totalPages: number }
export interface CommunityPermission {
  id: string
  code: string
  description: string | null
  category: string
  requiredPermissionCodes: string[]
  conflictingPermissionCodes: string[]
  includedPermissionCodes: string[]
  includedByPermissionCodes: string[]
  overlappingPermissionCodes: string[]
  isEnforced: boolean
}
export interface CommunityRole { id: string; name: string; isDefault: boolean; memberCount: number; permissions: CommunityPermission[] }
export interface CommunityRoleInput { name: string; permissionCodes?: string[] }
export interface CommunityForm { name: string; description: string; isPublic: boolean; avatarUrl: string; coverUrl: string }
export interface CommunityBan { id: string; communityId: string; userId: string; username: string; displayName: string | null; bannedById: string; reason: string | null; createdAt: string; expiresAt: string | null }
export interface CommunityBanPage { items: CommunityBan[]; page: number; pageSize: number; totalCount: number; totalPages: number }
