import { useState, type ImgHTMLAttributes } from 'react'
import { cn } from '@/utils/cn'
export function Avatar({ className, alt = '', ...props }: ImgHTMLAttributes<HTMLImageElement>) {
  const [failed, setFailed] = useState(false)
  const source = typeof props.src === 'string' ? props.src : undefined
  const initial = alt.trim().slice(0, 1).toUpperCase()
  return <span className={cn('inline-flex size-10 shrink-0 items-center justify-center overflow-hidden rounded-full bg-primary/10 text-sm font-semibold text-primary', className)}>
    {source && !failed ? <img className="size-full object-cover" {...props} onError={() => setFailed(true)} /> : <span aria-hidden="true">{initial}</span>}
  </span>
}
