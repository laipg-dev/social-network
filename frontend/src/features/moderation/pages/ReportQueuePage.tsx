import { useState } from 'react'
import { Link } from 'react-router-dom'
import { Filter, Flag, RefreshCw } from 'lucide-react'
import { Badge } from '@/components/ui/Badge'
import { Button } from '@/components/ui/Button'
import { Card } from '@/components/ui/Card'
import { EmptyState } from '@/components/feedback/EmptyState'
import { ErrorState } from '@/components/feedback/ErrorState'
import { ApiFailureMessage } from '@/features/auth/pages/form'
import { useReportList } from '../hooks'
import type { ReportStatus, ReportTargetType } from '../types'

const statuses: Array<ReportStatus | ''> = ['', 'PENDING', 'UNDER_REVIEW', 'ESCALATED', 'RESOLVED', 'DISMISSED']
const targets: Array<ReportTargetType | ''> = ['', 'USER', 'POST', 'COMMENT', 'ROOM_MESSAGE', 'DIRECT_MESSAGE']
export function ReportQueuePage() {
  const [status, setStatus] = useState<ReportStatus | ''>('PENDING')
  const [targetType, setTargetType] = useState<ReportTargetType | ''>('')
  const [page, setPage] = useState(1)
  const query = useReportList({ status, targetType, page, pageSize: 25 })
  const data = query.data
  const hasNext = Boolean(data && data.page * data.pageSize < data.total)
  const select = (setter: (value: never) => void) => (event: React.ChangeEvent<HTMLSelectElement>) => { setter(event.target.value as never); setPage(1) }
  return <div className="mx-auto max-w-5xl space-y-5">
    <header className="flex flex-wrap items-end justify-between gap-3"><div><p className="text-sm font-medium text-primary">Moderator workspace</p><h1 className="mt-1 text-2xl font-semibold tracking-tight">Report queue</h1><p className="mt-1 text-sm text-muted-foreground">Review reports and record moderation decisions.</p></div><Button variant="outline" size="sm" onClick={() => void query.refetch()} disabled={query.isFetching}><RefreshCw size={15} className={query.isFetching ? 'animate-spin' : ''}/>Refresh</Button></header>
    <Card className="flex flex-wrap items-center gap-3 p-4"><Filter size={17} className="text-muted-foreground"/><label className="text-sm">Status <select value={status} onChange={select(setStatus)} className="ml-2 rounded-lg border border-border bg-white px-3 py-2"><option value="">All statuses</option>{statuses.slice(1).map(x => <option key={x} value={x}>{x.replace('_', ' ')}</option>)}</select></label><label className="text-sm">Target <select value={targetType} onChange={select(setTargetType)} className="ml-2 rounded-lg border border-border bg-white px-3 py-2"><option value="">All types</option>{targets.slice(1).map(x => <option key={x} value={x}>{x.replace('_', ' ')}</option>)}</select></label></Card>
    {query.isPending ? <Card className="p-8 text-center text-sm text-muted-foreground">Loading reports…</Card> : query.isError ? <Card><ErrorState message={ApiFailureMessage(query.error)} onRetry={() => void query.refetch()}/></Card> : !data?.rows.length ? <Card><EmptyState icon={<Flag size={20}/>} title="No reports in this view" description="Reports matching these filters will appear here."/></Card> : <Card className="divide-y divide-border overflow-hidden">
      {data.rows.map(report => <Link key={report.id} to={`/moderation/reports/${encodeURIComponent(report.id)}`} className="flex flex-wrap items-center gap-3 p-4 transition-colors hover:bg-secondary/40 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-ring"><span className="min-w-0 flex-1"><span className="flex flex-wrap items-center gap-2 font-medium"><span>{report.targetType.replace('_', ' ')}</span><Badge>{report.status.replace('_', ' ')}</Badge></span><span className="mt-1 block text-sm text-muted-foreground">{report.reason}{report.description ? ` · ${report.description}` : ''}</span><span className="mt-1 block text-xs text-muted-foreground">Target {report.targetId} · {new Date(report.createdAt).toLocaleString()}</span></span><span className="text-sm font-medium text-primary">Review →</span></Link>)}
      <div className="flex items-center justify-between p-3"><span className="text-xs text-muted-foreground">Page {data.page} · {data.total} reports</span><div className="flex gap-2"><Button size="sm" variant="outline" disabled={page <= 1 || query.isFetching} onClick={() => setPage(x => Math.max(1, x - 1))}>Previous</Button><Button size="sm" variant="outline" disabled={!hasNext || query.isFetching} onClick={() => setPage(x => x + 1)}>Next</Button></div></div>
    </Card>}
  </div>
}
