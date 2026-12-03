import { useState } from 'react'
import { Link } from 'react-router-dom'
import { ArrowRight, Flag, Search, ShieldCheck, UserCog } from 'lucide-react'
import { Button } from '@/components/ui/Button'
import { Card } from '@/components/ui/Card'
import { Input } from '@/components/ui/Input'
import { Dialog } from '@/components/ui/Dialog'
import { EmptyState } from '@/components/feedback/EmptyState'
import { ErrorState } from '@/components/feedback/ErrorState'
import { ApiFailureMessage } from '@/features/auth/pages/form'
import { useRoleHistory, useSetModerator } from '../hooks'

const uuidPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[1-5][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i

export function AdminDashboardPage() {
  const [userIdInput, setUserIdInput] = useState('')
  const [userId, setUserId] = useState('')
  const [dialog, setDialog] = useState<boolean | null>(null)
  const [success, setSuccess] = useState('')
  const [formError, setFormError] = useState('')
  const history = useRoleHistory(userId, Boolean(userId))
  const setModerator = useSetModerator()
  const submitLookup = (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault(); setSuccess(''); setFormError('')
    const candidate = userIdInput.trim()
    if (!uuidPattern.test(candidate)) { setFormError('Enter a valid user ID in UUID format.'); return }
    setUserId(candidate)
  }
  const submitRole = (isModerator: boolean) => {
    setModerator.mutate({ userId, isModerator }, { onSuccess: () => { setDialog(null); setSuccess(`Moderator role ${isModerator ? 'granted' : 'removed'} successfully.`) } })
  }
  return <div className="space-y-6">
    <section className="grid gap-4 md:grid-cols-2">
      <Card className="p-5"><div className="flex items-start gap-3"><span className="rounded-xl bg-primary/10 p-2 text-primary"><Flag size={19}/></span><div><h2 className="font-semibold">Moderation</h2><p className="mt-1 text-sm text-muted-foreground">Review reports and inspect moderation decisions using the shared moderation workspace.</p><Link to="/moderation/reports" className="mt-4 inline-flex items-center gap-2 text-sm font-medium text-primary">Open report queue <ArrowRight size={15}/></Link></div></div></Card>
      <Card className="p-5"><div className="flex items-start gap-3"><span className="rounded-xl bg-primary/10 p-2 text-primary"><ShieldCheck size={19}/></span><div><h2 className="font-semibold">Administrative history</h2><p className="mt-1 text-sm text-muted-foreground">Review recorded moderation actions. This history reflects only actions retained by the reporting system.</p><Link to="/admin/audit" className="mt-4 inline-flex items-center gap-2 text-sm font-medium text-primary">View moderation history <ArrowRight size={15}/></Link></div></div></Card>
    </section>
    <section className="space-y-4">
      <div><p className="text-sm font-medium text-primary">Global roles</p><h2 className="mt-1 text-xl font-semibold">Moderator access</h2><p className="mt-1 text-sm text-muted-foreground">The backend allows admins to grant or remove Moderator for a specific user ID. Admin role changes remain deployment managed.</p></div>
      <Card className="space-y-4 p-5">
        <form onSubmit={submitLookup} className="flex flex-col gap-3 sm:flex-row"><label className="min-w-0 flex-1 text-sm font-medium">User ID<Input className="mt-1" value={userIdInput} onChange={event => setUserIdInput(event.target.value)} placeholder="xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx" autoComplete="off"/></label><Button type="submit" className="sm:mt-6"><Search size={16}/>Load role history</Button></form>
        {formError && <p role="alert" className="text-sm text-rose-700">{formError}</p>}
        {success && <p role="status" className="rounded-xl bg-emerald-50 p-3 text-sm text-emerald-800">{success}</p>}
        {setModerator.isError && <p role="alert" className="rounded-xl bg-rose-50 p-3 text-sm text-rose-700">{ApiFailureMessage(setModerator.error)}</p>}
        {userId && <div className="space-y-4 border-t border-border pt-4">
          <div className="flex flex-wrap items-center justify-between gap-3"><p className="break-all text-xs text-muted-foreground">Selected user: {userId}</p><div className="flex gap-2"><Button variant="outline" size="sm" disabled={setModerator.isPending} onClick={() => setDialog(true)}><UserCog size={15}/>Grant Moderator</Button><Button variant="outline" size="sm" disabled={setModerator.isPending} onClick={() => setDialog(false)}>Remove Moderator</Button></div></div>
          {history.isPending ? <p className="text-sm text-muted-foreground">Loading role history…</p> : history.isError ? <ErrorState message={ApiFailureMessage(history.error)} onRetry={() => void history.refetch()}/> : !history.data?.length ? <EmptyState title="No role changes recorded" description="This user has no recorded global role changes."/> : <div className="overflow-x-auto"><table className="w-full min-w-[36rem] text-left text-sm"><thead className="text-xs uppercase tracking-wide text-muted-foreground"><tr><th className="py-2 pr-4">Previous role</th><th className="py-2 pr-4">New role</th><th className="py-2 pr-4">Changed by</th><th className="py-2">Date</th></tr></thead><tbody className="divide-y divide-border">{history.data.map(change => <tr key={change.id}><td className="py-3 pr-4">{change.previousRole}</td><td className="py-3 pr-4 font-medium">{change.newRole}</td><td className="break-all py-3 pr-4 text-xs text-muted-foreground">{change.actorId}</td><td className="py-3 text-xs text-muted-foreground">{new Date(change.createdAt).toLocaleString()}</td></tr>)}</tbody></table></div>}
        </div>}
      </Card>
    </section>
    <Dialog open={dialog !== null} onClose={() => setDialog(null)} title={dialog ? 'Grant Moderator access?' : 'Remove Moderator access?'}><div className="space-y-4"><p className="text-sm text-muted-foreground">This change applies to user <span className="break-all font-medium text-foreground">{userId}</span> and is recorded in global role history. The backend does not permit this endpoint to modify an Admin account.</p><div className="flex justify-end gap-2"><Button variant="outline" onClick={() => setDialog(null)}>Cancel</Button><Button disabled={setModerator.isPending} onClick={() => submitRole(Boolean(dialog))}>{setModerator.isPending ? 'Saving…' : 'Confirm change'}</Button></div></div></Dialog>
  </div>
}
