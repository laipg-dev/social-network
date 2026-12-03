import { useState, type FormEvent } from 'react'
import { Button } from '@/components/ui/Button'
import { Textarea } from '@/components/ui/Textarea'
import { FormAlert, ApiFailureMessage } from '@/features/auth/pages/form'
import type { Comment } from '../types'
import { ReportAction } from '@/features/reports/ReportAction'

export function CommentItem({ comment, currentUserId, busy, onEdit, onDelete }: { comment: Comment; currentUserId?: string; busy: boolean; onEdit: (content: string) => Promise<void>; onDelete: () => void }) {
  const [editing, setEditing] = useState(false)
  const [content, setContent] = useState(comment.content)
  const [error, setError] = useState('')
  const mine = Boolean(currentUserId && currentUserId === comment.authorId)
  const submit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    const normalized = content.trim()
    setError('')
    if (!normalized) { setError('A comment cannot be empty.'); return }
    if (normalized.length > 5000) { setError('Comments must be 5,000 characters or fewer.'); return }
    try { await onEdit(normalized); setEditing(false) } catch (failure) { setError(ApiFailureMessage(failure)) }
  }
  return <article className="border-b border-border py-4 last:border-b-0" aria-label={`Comment by ${mine ? 'you' : 'member'}`}>
    <header className="flex flex-wrap items-baseline gap-x-2 gap-y-1"><span className="text-sm font-semibold">{mine ? 'You' : 'Member'}</span><time className="text-xs text-muted-foreground" dateTime={comment.createdAt} title={new Date(comment.createdAt).toLocaleString()}>{new Date(comment.createdAt).toLocaleString()}</time>{comment.updatedAt && <span className="text-xs text-muted-foreground">Edited</span>}</header>
    {editing ? <form className="mt-2 space-y-2" onSubmit={event => void submit(event)}><label htmlFor={`edit-comment-${comment.id}`} className="sr-only">Edit comment</label><Textarea id={`edit-comment-${comment.id}`} value={content} onChange={event => setContent(event.target.value)} maxLength={5000} rows={3}/>{error && <FormAlert>{error}</FormAlert>}<div className="flex justify-end gap-2"><Button type="button" size="sm" variant="outline" disabled={busy} onClick={() => { setContent(comment.content); setEditing(false); setError('') }}>Cancel</Button><Button size="sm" disabled={busy || !content.trim()}>{busy ? 'Savingâ€¦' : 'Save'}</Button></div></form> : <><p className="mt-2 whitespace-pre-wrap break-words text-sm leading-6 text-slate-700">{comment.content}</p>{!mine && <div className="mt-2"><ReportAction targetType="COMMENT" targetId={comment.id}/></div>}{mine && <div className="mt-2 flex gap-2"><Button variant="ghost" size="sm" onClick={() => setEditing(true)}>Edit</Button><Button variant="ghost" size="sm" className="text-rose-600" onClick={onDelete}>Delete</Button></div>}</>}
  </article>
}
