import { useEffect, useState } from 'react'
import { Button } from '@/components/ui/Button'
import { Card } from '@/components/ui/Card'
import { EmptyState } from '@/components/feedback/EmptyState'
import { ErrorState } from '@/components/feedback/ErrorState'
import { FeedPostCard } from '@/features/feed/components/FeedPostCard'
import { FeedSkeleton } from '@/features/feed/components/FeedSkeleton'
import { DeletePostDialog } from '@/features/posts/components/DeletePostDialog'
import { EditPostDialog } from '@/features/posts/components/EditPostDialog'
import { PostActions } from '@/features/posts/components/PostActions'
import type { Post } from '@/features/posts/types'
import { useAuth } from '@/features/auth/hooks/context'
import { useProfilePosts } from '../hooks/useUsers'
import { nextProfilePostsPage } from '../hooks/profilePostsQuery'

export function ProfilePosts({ userId }: { userId: string }) {
  const [page, setPage] = useState(1)
  const [editingPost, setEditingPost] = useState<Post | null>(null)
  const [deletingPost, setDeletingPost] = useState<Post | null>(null)
  const posts = useProfilePosts(userId, page)
  const { user } = useAuth()

  useEffect(() => {
    if (posts.data && page > Math.max(1, posts.data.totalPages)) setPage(Math.max(1, posts.data.totalPages))
  }, [page, posts.data])

  if (posts.isPending) return <section aria-labelledby="profile-posts-heading"><h2 id="profile-posts-heading" className="mb-3 text-lg font-semibold">Posts</h2><FeedSkeleton/></section>
  if (posts.isError || !posts.data) return <section aria-labelledby="profile-posts-heading"><h2 id="profile-posts-heading" className="mb-3 text-lg font-semibold">Posts</h2><Card><ErrorState message="Posts could not be loaded." onRetry={() => void posts.refetch()}/></Card></section>

  const pageCount = Math.max(1, posts.data.totalPages)
  const nextPage = nextProfilePostsPage(posts.data)
  return <section className="space-y-4" aria-labelledby="profile-posts-heading">
    <h2 id="profile-posts-heading" className="text-lg font-semibold">Posts</h2>
    {posts.data.items.length === 0 ? <Card><EmptyState title="No posts yet" description="There are no posts to show on this profile."/></Card> : <>
      <div className="space-y-4">{posts.data.items.map(post => <div key={post.id}><FeedPostCard post={post}/><PostActions post={post} currentUserId={user?.userId} onEdit={setEditingPost} onDelete={setDeletingPost}/></div>)}</div>
      {pageCount > 1 && <div className="flex items-center justify-between gap-3"><p className="text-sm text-muted-foreground">Page {posts.data.page} of {pageCount} · {posts.data.totalCount} posts</p><div className="flex gap-2"><Button variant="outline" size="sm" disabled={page <= 1 || posts.isFetching} onClick={() => setPage(current => current - 1)}>Previous</Button><Button variant="outline" size="sm" disabled={nextPage === undefined || posts.isFetching} onClick={() => { if (nextPage !== undefined) setPage(nextPage) }}>Next</Button></div></div>}
    </>}
    <EditPostDialog post={editingPost} onClose={() => setEditingPost(null)}/>
    <DeletePostDialog post={deletingPost} onClose={() => setDeletingPost(null)}/>
  </section>
}
