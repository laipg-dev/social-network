import { Card } from '@/components/ui/Card'
import { Skeleton } from '@/components/ui/Skeleton'

export function FeedSkeleton() {
  return <div aria-label="Loading feed" className="space-y-4" role="status">
    {[0, 1, 2].map(item => <Card key={item} className="p-5 sm:p-6"><div className="flex items-center gap-3"><Skeleton className="size-11 rounded-full"/><div className="space-y-2"><Skeleton className="h-3.5 w-32"/><Skeleton className="h-3 w-20"/></div></div><div className="mt-5 space-y-2"><Skeleton className="h-3.5 w-full"/><Skeleton className="h-3.5 w-4/5"/></div></Card>)}
    <span className="sr-only">Loading posts…</span>
  </div>
}
