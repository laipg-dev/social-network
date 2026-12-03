import { useState } from 'react'
import { UserMinus, UserPlus, Ban } from 'lucide-react'
import { Button } from '@/components/ui/Button'
import { Dialog } from '@/components/ui/Dialog'
import { ApiFailureMessage } from '@/features/auth/pages/form'
import { useAuth } from '@/features/auth/hooks/context'
import { useFollowStatus, useIsBlocked, useSocialGraphActions } from '../hooks/useSocialGraph'

export function FollowBlockActions({ userId }: { userId: string }) {
  const { user } = useAuth()
  const ownProfile = user?.userId === userId
  const status = useFollowStatus(ownProfile ? '' : userId)
  const blocked = useIsBlocked(ownProfile ? '' : userId)
  const actions = useSocialGraphActions(userId)
  const [confirmBlock, setConfirmBlock] = useState(false)
  const [error, setError] = useState('')
  if (ownProfile) return null
  const busy = status.isLoading || blocked.isLoading || actions.follow.isPending || actions.unfollow.isPending || actions.block.isPending || actions.unblock.isPending
  const failure = actions.follow.error || actions.unfollow.error || actions.block.error || actions.unblock.error || status.error || blocked.error
  const reportError = failure ? ApiFailureMessage(failure) : ''
  const run = (action: () => Promise<unknown>) => { setError(''); void action().catch(e => setError(ApiFailureMessage(e))) }
  return <div className="mt-4 space-y-2" aria-live="polite">
    {blocked.isError ? <p role="alert" className="text-sm text-rose-700">Block state could not be loaded. <button className="underline" onClick={() => void blocked.refetch()}>Retry</button></p> : <div className="flex flex-wrap gap-2">
      {status.isError ? <span className="self-center text-xs text-rose-700">Follow state unavailable. <button className="underline" onClick={() => void status.refetch()}>Retry</button></span> : <Button size="sm" variant={status.data?.isFollowing ? 'outline' : 'primary'} disabled={busy} onClick={() => run(() => status.data?.isFollowing ? actions.unfollow.mutateAsync(userId) : actions.follow.mutateAsync(userId))}>{status.data?.isFollowing ? <><UserMinus size={15}/>Unfollow</> : <><UserPlus size={15}/>Follow</>}</Button>}
      {blocked.data ? <Button size="sm" variant="outline" disabled={busy} onClick={() => run(() => actions.unblock.mutateAsync(userId))}><Ban size={15}/>Unblock</Button> : <Button size="sm" variant="outline" disabled={busy} onClick={() => setConfirmBlock(true)}><Ban size={15}/>Block</Button>}
    </div>}
    {(error || reportError) && <p role="alert" className="text-sm text-rose-700">{error || reportError}</p>}
    <Dialog open={confirmBlock} onClose={() => { if (!actions.block.isPending) setConfirmBlock(false) }} title="Block this person?"><p className="text-sm text-muted-foreground">They will no longer appear in search or follow lists, and you will not be able to follow each other. Blocking does not remove an existing friendship or follow relationship.</p><div className="mt-5 flex justify-end gap-2"><Button variant="outline" disabled={actions.block.isPending} onClick={() => setConfirmBlock(false)}>Cancel</Button><Button disabled={actions.block.isPending} onClick={() => actions.block.mutate(userId, { onSuccess: () => setConfirmBlock(false), onError: e => setError(ApiFailureMessage(e)) })}>{actions.block.isPending ? 'Blocking…' : 'Block person'}</Button></div></Dialog>
  </div>
}
