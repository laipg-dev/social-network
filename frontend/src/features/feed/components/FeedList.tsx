import { Button } from '@/components/ui/Button'
import type { FeedPost } from '../types'
import { FeedPostCard } from './FeedPostCard'
import { FeedSkeleton } from './FeedSkeleton'
import { PostActions } from '@/features/posts/components/PostActions'
import type { Post } from '@/features/posts/types'

export function FeedList({ posts, hasNextPage, isFetchingNextPage, currentUserId, onEdit, onDelete, onLoadMore }: { posts: FeedPost[]; hasNextPage: boolean; isFetchingNextPage: boolean; currentUserId?: string; onEdit: (post: Post) => void; onDelete: (post: Post) => void; onLoadMore: () => void }) {
  return <div className="space-y-4">
    {posts.map(post => <div key={post.id}><FeedPostCard post={post}/><PostActions post={post} currentUserId={currentUserId} onEdit={onEdit} onDelete={onDelete}/></div>)}
    {isFetchingNextPage && <FeedSkeleton/>}
    {hasNextPage && <div className="flex justify-center py-2"><Button variant="outline" onClick={onLoadMore} disabled={isFetchingNextPage}>{isFetchingNextPage ? 'Loading more…' : 'Load more posts'}</Button></div>}
  </div>
}
