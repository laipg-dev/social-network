import { useState } from 'react'
import { Link } from 'react-router-dom'
import { ClipboardList, RefreshCw } from 'lucide-react'
import { Button } from '@/components/ui/Button'
import { Card } from '@/components/ui/Card'
import { Input } from '@/components/ui/Input'
import { EmptyState } from '@/components/feedback/EmptyState'
import { ErrorState } from '@/components/feedback/ErrorState'
import { ApiFailureMessage } from '@/features/auth/pages/form'
import { useModerationAudit } from '../hooks'

const pageSize = 50
export function AdminAuditPage() {
  const [input, setInput] = useState('')
  const [reportId, setReportId] = useState('')
  const [page, setPage] = useState(1)
  const query = useModerationAudit(page, pageSize, reportId)
  const filter = (event: React.FormEvent<HTMLFormElement>) => { event.preventDefault(); setPage(1); setReportId(input.trim()) }
  const rows = query.data ?? []
  return <div className="space-y-5">
    <header className="flex flex-wrap items-end justify-between gap-3"><div><p className="text-sm font-medium text-primary">Admin workspace</p><h2 className="mt-1 text-2xl font-semibold tracking-tight">Moderation history</h2><p className="mt-1 text-sm text-muted-foreground">Recorded actions from the reporting and moderation workflow.</p></div><Button variant="outline" size="sm" onClick={() => void query.refetch()} disabled={query.isFetching}><RefreshCw size={15} className={query.isFetching ? 'animate-spin' : ''}/>Refresh</Button></header>
    <Card className="p-4"><form onSubmit={filter} className="flex flex-col gap-3 sm:flex-row sm:items-end"><label className="min-w-0 flex-1 text-sm font-medium">Filter by report ID (optional)<Input className="mt-1" value={input} onChange={event => setInput(event.target.value)} placeholder="Report UUID"/></label><Button type="submit">Apply filter</Button></form></Card>
    {query.isPending ? <Card className="p-8 text-center text-sm text-muted-foreground">Loading moderation history…</Card> : query.isError ? <Card><ErrorState message={ApiFailureMessage(query.error)} onRetry={() => void query.refetch()}/></Card> : rows.length === 0 ? <Card><EmptyState icon={<ClipboardList size={20}/>} title="No actions on this page" description={page > 1 ? 'There are no more matching actions.' : 'Recorded moderation actions will appear here.'}/></Card> : <Card className="overflow-hidden"><div className="divide-y divide-border">{rows.map(row => <article key={row.id} className="space-y-1 p-4"><div className="flex flex-wrap items-center justify-between gap-2"><h3 className="font-medium">{row.actionType.replaceAll('_', ' ')}</h3><time className="text-xs text-muted-foreground">{new Date(row.createdAt).toLocaleString()}</time></div><p className="text-xs text-muted-foreground">Moderator {row.moderatorId} · {row.previousState ?? '—'}{row.newState ? ` → ${row.newState}` : ''}</p>{row.note && <p className="whitespace-pre-wrap text-sm text-muted-foreground">{row.note}</p>}<Link className="inline-block text-xs font-medium text-primary hover:underline" to={`/moderation/reports/${encodeURIComponent(row.reportId)}`}>Open related report</Link></article>)}</div><div className="flex items-center justify-between border-t border-border p-3"><span className="text-xs text-muted-foreground">Page {page} · {rows.length} entries</span><div className="flex gap-2"><Button size="sm" variant="outline" disabled={page <= 1 || query.isFetching} onClick={() => setPage(value => Math.max(1, value - 1))}>Previous</Button><Button size="sm" variant="outline" disabled={rows.length < pageSize || query.isFetching} onClick={() => setPage(value => value + 1)}>Next</Button></div></div></Card>}
  </div>
}
