import { useMemo, useState } from 'react'
import { useAuth } from '@/features/auth/hooks/context'
import { Card } from '@/components/ui/Card'
import type { Comment } from '../types'
import { useComments } from '../hooks/useComments'
import { CommentComposer } from './CommentComposer'
import { CommentList } from './CommentList'
import { DeleteCommentDialog } from './DeleteCommentDialog'

export function CommentsPanel({ postId }: { postId: string }) {
  const { user } = useAuth()
  const comments = useComments(postId)
  const [deleting, setDeleting] = useState<Comment | null>(null)
  const queryComments = useMemo(() => {
    const seen = new Set<string>()
    return (comments.query.data?.pages.flatMap(page => page.items) ?? []).filter(comment => {
      if (seen.has(comment.id)) return false
      seen.add(comment.id)
      return true
    })
  }, [comments.query.data])
  const firstPage = comments.query.data?.pages[0]
  const totalCount = firstPage?.totalCount ?? queryComments.length
  const isSignedIn = Boolean(user)

  return <Card className="overflow-hidden"><section aria-labelledby="comments-heading" className="p-5 sm:p-6"><div className="mb-4 flex items-baseline justify-between gap-3"><h2 id="comments-heading" className="font-semibold">Comments <span className="text-sm font-normal text-muted-foreground">{totalCount}</span></h2></div>{isSignedIn ? <CommentComposer busy={comments.create.isPending} onSubmit={async content => { await comments.create.mutateAsync(content) }}/> : <p className="rounded-xl bg-slate-50 p-3 text-sm text-muted-foreground">Sign in to add a comment.</p>}</section><div className="border-t border-border px-5 sm:px-6"><CommentList comments={queryComments} currentUserId={user?.userId} loading={comments.query.isPending} error={comments.query.isError} hasMore={Boolean(comments.query.hasNextPage)} loadingMore={comments.query.isFetchingNextPage} editPending={comments.update.isPending} onRetry={() => { if (comments.query.isFetchNextPageError) void comments.query.fetchNextPage(); else void comments.query.refetch() }} onLoadMore={() => { if (comments.query.hasNextPage && !comments.query.isFetchingNextPage) void comments.query.fetchNextPage() }} onEdit={async (comment, content) => { await comments.update.mutateAsync({ id: comment.id, content }) }} onDelete={setDeleting}/></div><DeleteCommentDialog comment={deleting} busy={comments.remove.isPending} onClose={() => setDeleting(null)} onConfirm={async () => { if (deleting) await comments.remove.mutateAsync(deleting.id) }}/></Card>
}
