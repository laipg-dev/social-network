import { Link } from 'react-router-dom'
import { Card } from '@/components/ui/Card'
import { FeedPostCard } from '@/features/feed/components/FeedPostCard'
import { PostActions } from './PostActions'
import type { Post } from '../types'
import { CommentsPanel } from '@/features/comments/components/CommentsPanel'

export function PostDetail({ post, currentUserId, onEdit, onDelete }: { post: Post; currentUserId?: string; onEdit: (post: Post) => void; onDelete: (post: Post) => void }) {
  return <div className="mx-auto max-w-3xl space-y-4"><Link to="/" className="inline-flex rounded-lg text-sm font-medium text-primary hover:text-indigo-700 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring">← Back to feed</Link><div><FeedPostCard post={post}/><PostActions post={post} currentUserId={currentUserId} onEdit={onEdit} onDelete={onDelete} showDetailsLink={false}/></div><Card className="p-4 text-xs text-muted-foreground">{post.updatedAt ? `Edited ${new Date(post.updatedAt).toLocaleString()}` : `Posted ${new Date(post.createdAt).toLocaleString()}`}</Card><CommentsPanel postId={post.id}/></div>
}
