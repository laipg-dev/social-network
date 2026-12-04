export const profilePostsQueryRoot = ['profile-posts'] as const

export function profilePostsQueryKey(userId: string, page: number) {
  return [...profilePostsQueryRoot, userId, page] as const
}

export function nextProfilePostsPage(lastPage: { page: number; totalPages: number }) {
  return lastPage.page < lastPage.totalPages ? lastPage.page + 1 : undefined
}
