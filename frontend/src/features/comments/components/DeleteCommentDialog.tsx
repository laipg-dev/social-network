import { Dialog } from '@/components/ui/Dialog'
import { Button } from '@/components/ui/Button'
import { FormAlert, ApiFailureMessage } from '@/features/auth/pages/form'
import { useState } from 'react'
import type { Comment } from '../types'

export function DeleteCommentDialog({ comment, busy, onClose, onConfirm }: { comment: Comment | null; busy: boolean; onClose: () => void; onConfirm: () => Promise<void> }) {
  const [error, setError] = useState('')
  return <Dialog open={Boolean(comment)} title="Delete comment" onClose={onClose}>{comment && <div className="space-y-4"><p className="text-sm leading-6 text-slate-600">Delete this comment? This cannot be undone.</p><blockquote className="max-h-24 overflow-hidden rounded-xl bg-slate-50 p-3 text-sm text-slate-600">{comment.content}</blockquote>{error && <FormAlert>{error}</FormAlert>}<div className="flex justify-end gap-2"><Button variant="outline" disabled={busy} onClick={onClose}>Cancel</Button><Button className="bg-rose-600 hover:bg-rose-700" disabled={busy} onClick={() => { setError(''); void onConfirm().then(onClose).catch(failure => setError(ApiFailureMessage(failure))) }}>{busy ? 'Deleting…' : 'Delete comment'}</Button></div></div>}</Dialog>
}
