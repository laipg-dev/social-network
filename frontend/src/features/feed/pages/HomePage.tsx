import { useMemo, useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { RefreshCw } from 'lucide-react'
import { useAuth } from '@/features/auth/hooks/context'
import { Button } from '@/components/ui/Button'
import { Card } from '@/components/ui/Card'
import { PostComposer } from '@/features/posts/components/PostComposer'
import { EditPostDialog } from '@/features/posts/components/EditPostDialog'
import { DeletePostDialog } from '@/features/posts/components/DeletePostDialog'
import type { Post } from '@/features/posts/types'
import { FeedEmptyState } from '../components/FeedEmptyState'
import { FeedErrorState } from '../components/FeedErrorState'
import { FeedList } from '../components/FeedList'
import { FeedSkeleton } from '../components/FeedSkeleton'
import { feedQueryKey, useFeed } from '../hooks/useFeed'

export function HomePage() {
  const feed = useFeed()
  const queryClient = useQueryClient()
  const { user } = useAuth()
  const [editingPost, setEditingPost] = useState<Post | null>(null)
  const [deletingPost, setDeletingPost] = useState<Post | null>(null)
  const posts = useMemo(() => {
    const seen = new Set<string>()
    return (feed.data?.pages.flatMap(page => page.items) ?? []).filter(post => {
      if (seen.has(post.id)) return false
      seen.add(post.id)
      return true
    })
  }, [feed.data])

  const refresh = () => queryClient.resetQueries({ queryKey: feedQueryKey })

  return <section className="mx-auto max-w-3xl space-y-5" aria-labelledby="feed-heading">
    <div className="flex flex-wrap items-end justify-between gap-3">
      <div><p className="text-sm font-medium text-primary">Your community</p><h1 id="feed-heading" className="mt-1 text-2xl font-semibold tracking-tight">Home feed</h1><p className="mt-1 text-sm text-muted-foreground">Recent posts you can see.</p></div>
      <Button variant="outline" size="sm" onClick={() => void refresh()} disabled={feed.isFetching} aria-label="Refresh feed"><RefreshCw size={15} className={feed.isFetching ? 'animate-spin' : ''}/>Refresh</Button>
    </div>
    <PostComposer/>
    {feed.isPending ? <FeedSkeleton/> : feed.isError && posts.length === 0 ? <Card><FeedErrorState onRetry={() => void feed.refetch()}/></Card> : posts.length === 0 ? <Card><FeedEmptyState/></Card> : <FeedList posts={posts} currentUserId={user?.userId} onEdit={setEditingPost} onDelete={setDeletingPost} hasNextPage={Boolean(feed.hasNextPage)} isFetchingNextPage={feed.isFetchingNextPage} onLoadMore={() => { if (feed.hasNextPage && !feed.isFetchingNextPage) void feed.fetchNextPage() }}/>}
    {feed.isError && posts.length > 0 && <Card><FeedErrorState onRetry={() => void feed.fetchNextPage()}/></Card>}
    <EditPostDialog post={editingPost} onClose={() => setEditingPost(null)}/>
    <DeletePostDialog post={deletingPost} onClose={() => setDeletingPost(null)}/>
  </section>
}
