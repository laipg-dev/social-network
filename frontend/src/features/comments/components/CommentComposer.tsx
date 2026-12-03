import { useState, type FormEvent } from 'react'
import { Button } from '@/components/ui/Button'
import { Textarea } from '@/components/ui/Textarea'
import { FormAlert, ApiFailureMessage } from '@/features/auth/pages/form'

export function CommentComposer({ busy, onSubmit }: { busy: boolean; onSubmit: (content: string) => Promise<void> }) {
  const [content, setContent] = useState('')
  const [error, setError] = useState('')
  const submit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    const normalized = content.trim()
    setError('')
    if (!normalized) { setError('Write a comment before posting.'); return }
    if (normalized.length > 5000) { setError('Comments must be 5,000 characters or fewer.'); return }
    try { await onSubmit(normalized); setContent('') } catch (failure) { setError(ApiFailureMessage(failure)) }
  }
  return <form className="space-y-3" onSubmit={event => void submit(event)}>
    <label htmlFor="new-comment" className="sr-only">Write a comment</label><Textarea id="new-comment" value={content} onChange={event => setContent(event.target.value)} maxLength={5000} rows={3} placeholder="Write a comment…"/>
    {error && <FormAlert>{error}</FormAlert>}
    <div className="flex items-center justify-between gap-3"><span className="text-xs text-muted-foreground">{content.length}/5,000</span><Button size="sm" disabled={busy || !content.trim()}>{busy ? 'Posting…' : 'Comment'}</Button></div>
  </form>
}
