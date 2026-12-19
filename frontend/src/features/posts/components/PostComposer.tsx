import { useState } from 'react'
import { PenLine } from 'lucide-react'
import { Button } from '@/components/ui/Button'
import { Card } from '@/components/ui/Card'
import { PostForm } from './PostForm'
import { useCreatePost } from '../hooks/usePostMutations'

export function PostComposer({ communityId }: { communityId?: string }) {
  const [open, setOpen] = useState(false)
  const [notice, setNotice] = useState('')
  const create = useCreatePost()
  if (!open) return <Card className="p-4 sm:p-5"><div className="flex items-center gap-3"><span className="grid size-10 shrink-0 place-items-center rounded-full bg-indigo-50 text-primary"><PenLine size={18}/></span><button className="min-h-10 flex-1 rounded-full bg-slate-100 px-4 text-left text-sm text-muted-foreground hover:bg-slate-200 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring" onClick={() => { setNotice(''); setOpen(true) }}>Share an update…</button><Button size="sm" onClick={() => { setNotice(''); setOpen(true) }}>Create post</Button></div>{notice && <p role="status" className="mt-3 text-sm text-emerald-700">{notice}</p>}</Card>
  return <Card className="space-y-4 p-5 sm:p-6"><div><h2 className="font-semibold">Create a post</h2><p className="mt-1 text-sm text-muted-foreground">Share a thought or an image with your network.</p></div><PostForm communityId={communityId} busy={create.isPending} submitLabel="Publish post" onCancel={() => setOpen(false)} onSubmit={async input => { await create.mutateAsync(input); setOpen(false); setNotice('Your post was published.') }}/></Card>
}
