import { Bell, Check, RefreshCw, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { Button } from '@/components/ui/Button'
import { Card } from '@/components/ui/Card'
import { EmptyState } from '@/components/feedback/EmptyState'
import { ErrorState } from '@/components/feedback/ErrorState'
import { ApiFailureMessage } from '@/features/auth/pages/form'
import { useNotificationActions, useNotificationPage } from '../hooks/useNotifications'
import type { NotificationItem } from '../types'

function destination(item: NotificationItem): string | null {
  if (!item.referenceId) return item.type.startsWith('FRIEND_REQUEST_') ? '/friends' : null
  switch (item.referenceType) {
    case 'POST': return `/posts/${encodeURIComponent(item.referenceId)}`
    case 'FRIEND_REQUEST': return '/friends'
    case 'GROUP_CONVERSATION': return `/messages/${encodeURIComponent(item.referenceId)}`
    default: return null
  }
}

function notificationText(item: NotificationItem) {
  return item.title || item.content || 'You have a new notification.'
}

export function NotificationsPage() {
  const [page, setPage] = useState(1)
  const query = useNotificationPage(page)
  const actions = useNotificationActions()
  const navigate = useNavigate()
  const data = query.data
  const hasNext = Boolean(data && data.page * data.pageSize < data.totalCount)
  const open = (item: NotificationItem) => {
    if (!item.isRead) actions.markRead.mutate(item.id)
    const to = destination(item)
    if (to) navigate(to)
  }
  return <div className="mx-auto max-w-3xl space-y-5">
    <header className="flex flex-wrap items-end justify-between gap-3"><div><p className="text-sm font-medium text-primary">Your activity</p><h1 className="mt-1 text-2xl font-semibold tracking-tight">Notifications</h1><p className="mt-1 text-sm text-muted-foreground">Updates about your network and communities.</p></div><div className="flex gap-2"><Button variant="outline" size="sm" onClick={() => void query.refetch()} disabled={query.isFetching}><RefreshCw size={15} className={query.isFetching ? 'animate-spin' : ''}/>Refresh</Button><Button size="sm" variant="outline" disabled={!data?.unreadCount || actions.markAllRead.isPending} onClick={() => actions.markAllRead.mutate()}><Check size={15}/>Mark all read</Button></div></header>
    {actions.markAllRead.isError && <p role="alert" className="text-sm text-rose-600">Notifications could not be marked as read. Please try again.</p>}
    {query.isPending ? <Card className="divide-y divide-border">{Array.from({ length: 5 }, (_, i) => <div key={i} className="flex animate-pulse gap-3 p-4"><div className="size-11 rounded-full bg-slate-200"/><div className="flex-1 space-y-2 py-1"><div className="h-4 w-2/3 rounded bg-slate-200"/><div className="h-3 w-1/3 rounded bg-slate-100"/></div></div>)}</Card>
      : query.isError ? <Card><ErrorState message={ApiFailureMessage(query.error)} onRetry={() => void query.refetch()}/></Card>
      : !data?.items.length ? <Card className="p-6"><EmptyState icon={<Bell size={20}/>} title="You’re all caught up" description="New notifications will appear here."/></Card>
      : <Card className="divide-y divide-border overflow-hidden">{data.items.map(item => {
        const to = destination(item)
        const body = <div className={`flex min-w-0 flex-1 items-start gap-3 rounded-lg p-3 text-left transition-colors ${item.isRead ? 'hover:bg-secondary/60' : 'bg-primary/[0.045] hover:bg-primary/[0.08]'}`}><span aria-hidden="true" className="grid size-11 shrink-0 place-items-center rounded-full bg-indigo-50 text-indigo-700"><Bell size={17}/></span><span className="min-w-0 flex-1"><span className="block font-medium">{notificationText(item)}</span>{item.content && item.title && <span className="mt-1 block text-sm text-muted-foreground">{item.content}</span>}<time dateTime={item.createdAtUtc} className="mt-1 block text-xs text-muted-foreground">{new Date(item.createdAtUtc).toLocaleString()}</time></span>{!item.isRead && <span className="mt-2 size-2 shrink-0 rounded-full bg-primary" aria-label="Unread"/>}</div>
        return <div key={item.id} className="flex items-center gap-1 p-1">{to ? <button className="min-w-0 flex-1" onClick={() => open(item)}>{body}</button> : <div className="min-w-0 flex-1">{body}</div>}{!item.isRead && <Button size="icon" variant="ghost" aria-label="Mark as read" disabled={actions.markRead.isPending} onClick={() => actions.markRead.mutate(item.id)}><Check size={16}/></Button>}<Button size="icon" variant="ghost" aria-label="Delete notification" disabled={actions.remove.isPending} onClick={() => { if (window.confirm('Delete this notification?')) actions.remove.mutate(item.id) }}><Trash2 size={16}/></Button></div>
      })}<div className="flex items-center justify-between p-3"><span className="text-xs text-muted-foreground">Page {data.page} · {data.totalCount} notifications</span><div className="flex gap-2"><Button size="sm" variant="outline" disabled={page <= 1 || query.isFetching} onClick={() => setPage(x => Math.max(1, x - 1))}>Previous</Button><Button size="sm" variant="outline" disabled={!hasNext || query.isFetching} onClick={() => setPage(x => x + 1)}>Next</Button></div></div></Card>}
    {actions.markRead.isError && <p role="alert" className="text-sm text-rose-600">Notification could not be marked as read. Please retry.</p>}{actions.remove.isError && <p role="alert" className="text-sm text-rose-600">Notification could not be deleted. Please retry.</p>}
  </div>
}
