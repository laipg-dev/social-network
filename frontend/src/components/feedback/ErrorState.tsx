import { CircleAlert } from 'lucide-react'
import { Button } from '@/components/ui/Button'
export function ErrorState({ message = 'Something went wrong.', onRetry }: { message?: string; onRetry?: () => void }) { return <div role="alert" className="flex flex-col items-center px-6 py-12 text-center"><CircleAlert className="mb-3 text-rose-500" /><p className="text-sm text-muted-foreground">{message}</p>{onRetry && <Button className="mt-4" variant="outline" size="sm" onClick={onRetry}>Try again</Button>}</div> }
