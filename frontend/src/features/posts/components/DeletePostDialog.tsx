import { Dialog } from '@/components/ui/Dialog'
import { Button } from '@/components/ui/Button'
import { FormAlert, ApiFailureMessage } from '@/features/auth/pages/form'
import { useState } from 'react'
import { useDeletePost } from '../hooks/usePostMutations'
import type { Post } from '../types'

export function DeletePostDialog({ post, onClose, onDeleted }: { post: Post | null; onClose: () => void; onDeleted?: () => void }) {
  const deletion = useDeletePost()
  const [error, setError] = useState('')
  const name = post?.authorDisplayName || post?.authorUsername || 'this post'
  return <Dialog open={Boolean(post)} title="Delete post" onClose={onClose}>{post && <div className="space-y-4"><p className="text-sm leading-6 text-slate-600">Delete the post by <strong>{name}</strong>? This removes it from the feed and cannot be undone.</p>{post.content && <blockquote className="max-h-24 overflow-hidden rounded-xl bg-slate-50 p-3 text-sm text-slate-600">{post.content}</blockquote>}{error && <FormAlert>{error}</FormAlert>}<div className="flex justify-end gap-2"><Button variant="outline" onClick={onClose} disabled={deletion.isPending}>Cancel</Button><Button className="bg-rose-600 hover:bg-rose-700" disabled={deletion.isPending} onClick={() => { setError(''); void deletion.mutateAsync(post.id).then(() => { onClose(); onDeleted?.() }).catch(failure => setError(ApiFailureMessage(failure))) }}>{deletion.isPending ? 'Deleting…' : 'Delete post'}</Button></div></div>}</Dialog>
}
