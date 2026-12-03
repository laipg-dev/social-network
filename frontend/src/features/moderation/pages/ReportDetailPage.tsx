import { useState, type FormEvent } from 'react'
import { Link, useParams } from 'react-router-dom'
import { ArrowLeft, Check, Gavel, UserRound } from 'lucide-react'
import { ErrorState } from '@/components/feedback/ErrorState'
import { EmptyState } from '@/components/feedback/EmptyState'
import { Card } from '@/components/ui/Card'
import { Badge } from '@/components/ui/Badge'
import { Button } from '@/components/ui/Button'
import { Dialog } from '@/components/ui/Dialog'
import { ApiFailureMessage } from '@/features/auth/pages/form'
import { useReportDetail, useModerationMutations } from '../hooks'
import type { ReportStatus } from '../types'

type Action = 'QUARANTINE' | 'RESTORE' | 'WARN' | 'SUSPEND' | 'REINSTATE'
export function ReportDetailPage() {
  const { reportId = '' } = useParams()
  const query = useReportDetail(reportId)
  const mutations = useModerationMutations(reportId)
  const [dialog, setDialog] = useState<{ title: string; kind: 'status' | 'action'; value: string } | null>(null)
  const [reason, setReason] = useState('')
  const [duration, setDuration] = useState(24)
  const [note, setNote] = useState('')
  if (query.isPending) return <Card className="mx-auto max-w-3xl p-8 text-center text-sm text-muted-foreground">Loading report…</Card>
  if (query.isError) return <Card className="mx-auto max-w-3xl"><ErrorState message={ApiFailureMessage(query.error)} onRetry={() => void query.refetch()}/><div className="px-5 pb-5 text-center"><Link className="text-sm text-primary" to="/moderation/reports">Back to queue</Link></div></Card>
  if (!query.data) return <Card><EmptyState title="Report unavailable" description="This report could not be loaded."/></Card>
  const { report, targetContent, actions } = query.data
  const closed = report.status === 'RESOLVED' || report.status === 'DISMISSED'
  const submit = (event: FormEvent) => {
    event.preventDefault()
    if (!dialog) return
    if (dialog.kind === 'status') mutations.status.mutate({ status: dialog.value as ReportStatus, resolutionDetails: reason }, { onSuccess: () => setDialog(null) })
    else mutations.action.mutate({ action: dialog.value as Action, reason, ...(dialog.value === 'SUSPEND' ? { durationHours: duration } : {}) }, { onSuccess: () => setDialog(null) })
  }
  const openDialog = (kind: 'status' | 'action', value: string) => { setReason(''); setDialog({ kind, value, title: `${kind === 'status' ? 'Set report to' : 'Confirm'} ${value.replace('_', ' ').toLowerCase()}` }) }
  const error = [mutations.assign.error, mutations.status.error, mutations.note.error, mutations.action.error].find(Boolean)
  const canQuarantine = ['POST', 'COMMENT', 'ROOM_MESSAGE'].includes(report.targetType)
  return <div className="mx-auto max-w-3xl space-y-5">
    <Link to="/moderation/reports" className="inline-flex items-center gap-2 text-sm font-medium text-muted-foreground hover:text-foreground"><ArrowLeft size={16}/>Back to report queue</Link>
    <header><p className="text-sm font-medium text-primary">Report review</p><h1 className="mt-1 text-2xl font-semibold tracking-tight">{report.targetType.replace('_', ' ')} report <Badge className="ml-2">{report.status.replace('_', ' ')}</Badge></h1><p className="mt-2 text-sm text-muted-foreground">Submitted {new Date(report.createdAt).toLocaleString()} · Report {report.id}</p></header>
    {error && <p role="alert" className="rounded-xl bg-rose-50 p-3 text-sm text-rose-700">{ApiFailureMessage(error)}</p>}
    <Card className="space-y-4 p-5"><div><h2 className="text-sm font-semibold">Report details</h2><p className="mt-2 text-sm"><span className="text-muted-foreground">Reason:</span> {report.reason}</p>{report.description && <p className="mt-2 whitespace-pre-wrap text-sm text-muted-foreground">{report.description}</p>}</div><div className="border-t border-border pt-4"><h2 className="text-sm font-semibold">Reported target</h2><p className="mt-2 break-all text-sm text-muted-foreground">{report.targetType} · {report.targetId}</p>{targetContent !== null ? <blockquote className="mt-3 whitespace-pre-wrap rounded-xl bg-secondary/60 p-4 text-sm">{targetContent || '(No text content)'}</blockquote> : <p className="mt-3 text-sm text-muted-foreground">No target text is available. Private message content may require this report to be assigned to you.</p>}</div><div className="border-t border-border pt-4"><h2 className="text-sm font-semibold">Assignment</h2><p className="mt-1 text-sm text-muted-foreground">{report.assignedModeratorId ? `Assigned moderator ${report.assignedModeratorId}` : 'Unassigned'}</p><Button className="mt-3" size="sm" variant="outline" disabled={mutations.assign.isPending} onClick={() => mutations.assign.mutate()}><UserRound size={15}/>{mutations.assign.isPending ? 'Assigning…' : 'Assign to me'}</Button></div></Card>
    {!closed && <Card className="space-y-4 p-5"><h2 className="font-semibold">Review actions</h2><div className="flex flex-wrap gap-2">{(['UNDER_REVIEW', 'ESCALATED', 'RESOLVED', 'DISMISSED'] as ReportStatus[]).filter(x => x !== report.status).map(status => <Button key={status} size="sm" variant={status === 'RESOLVED' || status === 'DISMISSED' ? 'outline' : 'secondary'} disabled={mutations.status.isPending} onClick={() => openDialog('status', status)}>{status === 'RESOLVED' ? <Check size={15}/> : null}{status.replace('_', ' ')}</Button>)}</div><div className="flex flex-wrap gap-2 border-t border-border pt-4">{canQuarantine && <><Button size="sm" variant="outline" onClick={() => openDialog('action', 'QUARANTINE')}>Quarantine content</Button><Button size="sm" variant="outline" onClick={() => openDialog('action', 'RESTORE')}>Restore content</Button></>}<Button size="sm" variant="outline" onClick={() => openDialog('action', 'WARN')}>Warn target user</Button><Button size="sm" variant="outline" onClick={() => openDialog('action', 'SUSPEND')}>Suspend target user</Button>{report.targetType === 'USER' && <Button size="sm" variant="outline" onClick={() => openDialog('action', 'REINSTATE')}>Reinstate user</Button>}</div></Card>}
    <Card className="space-y-3 p-5"><h2 className="font-semibold">Internal note</h2><form className="space-y-3" onSubmit={event => { event.preventDefault(); mutations.note.mutate(note, { onSuccess: () => setNote('') }) }}><textarea required minLength={1} maxLength={2000} value={note} onChange={event => setNote(event.target.value)} placeholder="Add a note for the moderation record" className="min-h-24 w-full rounded-xl border border-border bg-white p-3 text-sm focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"/><Button size="sm" disabled={mutations.note.isPending || !note.trim()}><Gavel size={15}/>{mutations.note.isPending ? 'Saving…' : 'Add internal note'}</Button></form></Card>
    <Card className="divide-y divide-border p-5"><h2 className="mb-3 font-semibold">Moderation history</h2>{actions.length ? actions.map(action => <div key={action.id} className="py-3"><div className="flex flex-wrap justify-between gap-2 text-sm font-medium"><span>{action.actionType.replace('_', ' ')}</span><time className="text-xs font-normal text-muted-foreground">{new Date(action.createdAt).toLocaleString()}</time></div><p className="mt-1 text-xs text-muted-foreground">Moderator {action.moderatorId}{action.previousState || action.newState ? ` · ${action.previousState ?? '—'} → ${action.newState ?? '—'}` : ''}</p>{action.note && <p className="mt-1 whitespace-pre-wrap text-sm text-muted-foreground">{action.note}</p>}</div>) : <p className="py-3 text-sm text-muted-foreground">No actions recorded yet.</p>}</Card>
    <Dialog open={Boolean(dialog)} onClose={() => setDialog(null)} title={dialog?.title ?? 'Confirm moderation action'}><form onSubmit={submit} className="space-y-4"><p className="text-sm text-muted-foreground">This decision will be recorded in the moderation history.</p>{dialog?.kind === 'status' && (dialog.value === 'RESOLVED' || dialog.value === 'DISMISSED') ? <label className="block text-sm">Resolution details<textarea maxLength={2000} value={reason} onChange={event => setReason(event.target.value)} className="mt-1 min-h-20 w-full rounded-xl border border-border p-3"/></label> : dialog?.kind === 'action' ? <label className="block text-sm">Reason<textarea required minLength={1} maxLength={2000} value={reason} onChange={event => setReason(event.target.value)} className="mt-1 min-h-20 w-full rounded-xl border border-border p-3"/></label> : null}{dialog?.value === 'SUSPEND' && <label className="block text-sm">Duration in hours<input type="number" min={1} max={720} required value={duration} onChange={event => setDuration(Number(event.target.value))} className="mt-1 block w-full rounded-xl border border-border p-3"/></label>}<div className="flex justify-end gap-2"><Button type="button" variant="outline" onClick={() => setDialog(null)}>Cancel</Button><Button disabled={mutations.status.isPending || mutations.action.isPending || (dialog?.kind === 'action' && !reason.trim())}>{mutations.status.isPending || mutations.action.isPending ? 'Saving…' : 'Confirm'}</Button></div></form></Dialog>
  </div>
}
