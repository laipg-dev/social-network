import { useState } from 'react'
import { Link } from 'react-router-dom'
import { Card } from '@/components/ui/Card'
import { Button } from '@/components/ui/Button'
import { EmptyState } from '@/components/feedback/EmptyState'
import { ErrorState } from '@/components/feedback/ErrorState'
import { FeedPostCard } from '@/features/feed/components/FeedPostCard'
import { BookmarkButton } from './BookmarkButton'
import { useBookmarks } from './hooks'

export function BookmarksPage() {
  const [page, setPage] = useState(1)
  const query = useBookmarks(page)
  if (query.isPending) return <p role="status" className="p-8 text-center text-sm text-muted-foreground">Loading bookmarks…</p>
  if (query.isError) return <Card><ErrorState message="Bookmarks could not be loaded." onRetry={() => void query.refetch()}/></Card>
  const data = query.data
  return <section className="mx-auto max-w-3xl space-y-4"><header><h1 className="text-2xl font-semibold">Saved posts</h1><p className="mt-1 text-sm text-muted-foreground">Posts you have bookmarked.</p></header>{data.items.length === 0 ? <EmptyState title="No saved posts yet" description="Save a post from your feed to find it here."/> : data.items.map(post => <Card key={post.id} className="overflow-hidden"><FeedPostCard post={post}/><div className="flex items-center justify-between border-t border-border px-5 py-3"><Link className="text-sm font-medium text-primary" to={`/posts/${post.id}`}>View post</Link><BookmarkButton postId={post.id}/></div></Card>)}<div className="flex items-center justify-between"><span className="text-sm text-muted-foreground">Page {data.page} · {data.totalCount} saved</span><div className="flex gap-2"><Button variant="outline" disabled={page <= 1} onClick={() => setPage(p => p - 1)}>Previous</Button><Button variant="outline" disabled={page >= data.totalPages} onClick={() => setPage(p => p + 1)}>Next</Button></div></div></section>
}
