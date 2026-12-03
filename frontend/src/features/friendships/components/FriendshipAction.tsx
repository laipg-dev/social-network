import { useState } from 'react'
import { UserMinus, UserPlus, UserRoundCheck, UserRoundX } from 'lucide-react'
import { Button } from '@/components/ui/Button'
import { Dialog } from '@/components/ui/Dialog'
import { useAuth } from '@/features/auth/hooks/context'
import { useFriendshipMutation, useFriendshipStatus, useRequestForUser } from '../hooks/useFriendships'

function actionError(error: unknown) {
  const status = (error as { status?: number })?.status
  if (status === 401) return 'Your session has expired. Sign in again to manage friends.'
  if (status === 403) return 'This relationship is unavailable, possibly because one of you has blocked the other.'
  if (status === 404) return 'This person or request is no longer available.'
  if (status === 409) return 'The relationship changed. Refresh and try again.'
  if (status === 400) return 'The request could not be completed. Check the details and try again.'
  return 'The action could not be completed. Check your connection and retry.'
}

export function FriendshipAction({ userId }: { userId: string }) {
  const { user } = useAuth()
  const statusQuery = useFriendshipStatus(userId)
  const incoming = useRequestForUser('incoming', userId, statusQuery.data?.status === 'REQUEST_RECEIVED')
  const outgoing = useRequestForUser('outgoing', userId, statusQuery.data?.status === 'REQUEST_SENT')
  const actions = useFriendshipMutation()
  const [confirming, setConfirming] = useState(false)
  const status = statusQuery.data?.status
  const pending = Object.values(actions).some(mutation => mutation.isPending)
  const error = Object.values(actions).find(mutation => mutation.isError)?.error
  const run = (operation: () => void) => { operation() }
  let action = null
  if (status === 'NONE') action = <Button disabled={pending || statusQuery.isFetching} onClick={() => run(() => actions.send.mutate(userId))}><UserPlus size={16}/>Add friend</Button>
  else if (status === 'REQUEST_SENT') {
    const request = outgoing.data
    action = <Button variant="outline" disabled={pending || !request} onClick={() => request && actions.cancel.mutate(request.id)}><UserRoundX size={16}/>Cancel request</Button>
  }
  else if (status === 'REQUEST_RECEIVED') {
    const request = incoming.data
    action = <div className="flex gap-2"><Button disabled={pending || !request} onClick={() => request && actions.accept.mutate(request.id)}><UserRoundCheck size={16}/>Accept request</Button><Button variant="outline" disabled={pending || !request} onClick={() => request && actions.reject.mutate(request.id)}>Decline</Button></div>
  }
  else if (status === 'FRIENDS') action = <Button variant="outline" disabled={pending} onClick={() => setConfirming(true)}><UserMinus size={16}/>Unfriend</Button>
  const requestLookup = status === 'REQUEST_SENT' ? outgoing : status === 'REQUEST_RECEIVED' ? incoming : null
  if (user?.userId === userId) return null
  return <div className="mt-5 space-y-2" aria-live="polite">
    {statusQuery.isLoading ? <Button disabled aria-label="Loading friendship status">Loading…</Button> : statusQuery.isError ? <div className="flex items-center gap-2 text-sm text-rose-700"><span>Friendship status unavailable.</span><Button size="sm" variant="outline" onClick={() => void statusQuery.refetch()}>Retry</Button></div> : action}
    {error && <p className="text-sm text-rose-700" role="alert">{actionError(error)} <button className="underline" onClick={() => void statusQuery.refetch()}>Refresh status</button></p>}
    {requestLookup?.isError && <p className="text-sm text-rose-700" role="alert">The request details could not be loaded. <button className="underline" onClick={() => void requestLookup.refetch()}>Retry</button></p>}
    {requestLookup?.isSuccess && !requestLookup.data && <p className="text-sm text-muted-foreground">This request may have changed. <button className="underline" onClick={() => void statusQuery.refetch()}>Refresh status</button></p>}
    <Dialog open={confirming} onClose={() => setConfirming(false)} title="Remove friend?"><p className="text-sm text-muted-foreground">This will remove this person from your friends.</p><div className="mt-5 flex justify-end gap-2"><Button variant="outline" onClick={() => setConfirming(false)}>Keep friend</Button><Button disabled={pending} onClick={() => actions.unfriend.mutate(userId, { onSuccess: () => setConfirming(false) })}>Remove friend</Button></div></Dialog>
  </div>
}
