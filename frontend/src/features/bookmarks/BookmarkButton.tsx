import { Bookmark } from 'lucide-react'
import { Button } from '@/components/ui/Button'
import { useBookmarkAction } from './hooks'

export function BookmarkButton({ postId }: { postId: string }) {
  const { status, mutation } = useBookmarkAction(postId)
  if (status.isError) return <Button variant="outline" size="sm" disabled title="Bookmark status unavailable">Bookmark unavailable</Button>
  const saved = status.data ?? false
  return <span className="inline-flex flex-wrap items-center gap-2"><Button variant={saved ? 'primary' : 'outline'} size="sm" aria-pressed={saved} disabled={status.isLoading || mutation.isPending} onClick={() => mutation.mutate(saved)}><Bookmark size={15} fill={saved ? 'currentColor' : 'none'}/>{mutation.isPending ? 'Saving…' : saved ? 'Saved' : 'Save'}</Button>{mutation.isError && <span role="alert" className="text-xs text-rose-700">Could not update saved posts.</span>}</span>
}
