import { LoaderCircle } from 'lucide-react'
export function LoadingIndicator({ label = 'Loading' }: { label?: string }) { return <div role="status" className="flex items-center gap-2 text-sm text-muted-foreground"><LoaderCircle className="animate-spin" size={18} /><span>{label}</span></div> }
