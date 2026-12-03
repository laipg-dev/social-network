import { Button } from '@/components/ui/Button'
import { Card } from '@/components/ui/Card'
import { EmptyState } from '@/components/feedback/EmptyState'
import { ErrorState } from '@/components/feedback/ErrorState'
import { Skeleton } from '@/components/ui/Skeleton'
import { MessageCircle } from 'lucide-react'
import type { Comment } from '../types'
import { CommentItem } from './CommentItem'

export function CommentList({ comments, currentUserId, loading, error, hasMore, loadingMore, editPending, onRetry, onLoadMore, onEdit, onDelete }: { comments: Comment[]; currentUserId?: string; loading: boolean; error: boolean; hasMore: boolean; loadingMore: boolean; editPending: boolean; onRetry: () => void; onLoadMore: () => void; onEdit: (comment: Comment, content: string) => Promise<void>; onDelete: (comment: Comment) => void }) {
  if (loading) return <div role="status" aria-label="Loading comments" className="space-y-3 py-3"><Skeleton className="h-16 w-full"/><Skeleton className="h-16 w-full"/><span className="sr-only">Loading comments…</span></div>
  if (error && comments.length === 0) return <Card><ErrorState message="Comments couldn’t be loaded." onRetry={onRetry}/></Card>
  if (!comments.length) return <EmptyState icon={<MessageCircle size={20}/>} title="No comments yet" description="Start the conversation with a comment."/>
  return <div><div className="divide-y-0">{comments.map(comment => <CommentItem key={comment.id} comment={comment} currentUserId={currentUserId} busy={editPending} onEdit={content => onEdit(comment, content)} onDelete={() => onDelete(comment)}/>)}</div>{error && <ErrorState message="More comments couldn’t be loaded." onRetry={onRetry} />}{hasMore && <div className="flex justify-center py-3"><Button variant="outline" size="sm" disabled={loadingMore} onClick={onLoadMore}>{loadingMore ? 'Loading…' : 'Load more comments'}</Button></div>}</div>
}
