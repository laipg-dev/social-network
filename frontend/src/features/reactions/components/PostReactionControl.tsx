import { useAuth } from '@/features/auth/hooks/context'
import { Button } from '@/components/ui/Button'
import { ApiFailureMessage } from '@/features/auth/pages/form'
import { usePostReaction } from '../hooks/usePostReaction'
import { reactionTypes, type ReactionType } from '../types'

const reactionLabel: Record<ReactionType, string> = { LIKE: 'Like', LOVE: 'Love', HAHA: 'Haha', WOW: 'Wow', SAD: 'Sad', ANGRY: 'Angry' }
const reactionEmoji: Record<ReactionType, string> = { LIKE: '👍', LOVE: '❤️', HAHA: '😂', WOW: '😮', SAD: '😢', ANGRY: '😠' }

export function PostReactionControl({ postId }: { postId: string }) {
  const { user } = useAuth()
  const { query, set, remove } = usePostReaction(postId)
  const summary = query.data
  const pending = set.isPending || remove.isPending
  const current = summary?.currentUserReaction ?? null

  const choose = (type: ReactionType) => {
    if (!user || pending) return
    if (current === type) void remove.mutateAsync()
    else void set.mutateAsync(type)
  }

  return <div className="flex flex-wrap items-center gap-x-3 gap-y-2 border-t border-border px-5 py-3 sm:px-6" aria-label="Post reactions">
    <div className="flex flex-wrap items-center gap-1">
      {reactionTypes.map(type => <Button key={type} type="button" variant={current === type ? 'secondary' : 'ghost'} size="sm" disabled={!user || pending || query.isPending} aria-pressed={current === type} aria-label={`${reactionLabel[type]} reaction${summary?.counts[type] ? `, ${summary.counts[type]}` : ''}`} title={reactionLabel[type]} onClick={() => choose(type)}><span aria-hidden="true">{reactionEmoji[type]}</span>{summary?.counts[type] ? <span className="text-xs tabular-nums">{summary.counts[type]}</span> : null}</Button>)}
    </div>
    <span className="text-xs text-muted-foreground" aria-live="polite">{query.isPending ? 'Loading reactions…' : summary ? `${summary.totalCount} ${summary.totalCount === 1 ? 'reaction' : 'reactions'}` : ''}</span>
    {query.isError && <span role="alert" className="w-full text-xs text-rose-600">{ApiFailureMessage(query.error)}</span>}
    {(set.isError || remove.isError) && <span role="alert" className="w-full text-xs text-rose-600">{ApiFailureMessage(set.error ?? remove.error)}</span>}
    {!user && <span className="text-xs text-muted-foreground">Sign in to react.</span>}
  </div>
}
