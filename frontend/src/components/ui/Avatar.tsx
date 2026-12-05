import { useEffect, useState, type ImgHTMLAttributes } from 'react'
import { cn } from '@/utils/cn'
import { resolveMediaUrl } from '@/utils/mediaUrl'
export function Avatar({ className, alt = '', ...props }: ImgHTMLAttributes<HTMLImageElement>) {
  const [failed, setFailed] = useState(false)
  const [loaded, setLoaded] = useState(false)
  const source = typeof props.src === 'string' ? resolveMediaUrl(props.src) : undefined
  const initial = alt.trim().slice(0, 1).toUpperCase()
  useEffect(() => {
    setFailed(false)
    setLoaded(false)
  }, [source])
  return <span className={cn('relative inline-flex size-10 shrink-0 items-center justify-center overflow-hidden rounded-full bg-primary/10 text-sm font-semibold text-primary', className)}>
    {(!source || failed || !loaded) && <span aria-hidden="true">{initial}</span>}
    {source && !failed && <img className={cn('absolute inset-0 size-full object-cover transition-opacity', loaded ? 'opacity-100' : 'opacity-0')} {...props} src={source} onLoad={() => setLoaded(true)} onError={() => setFailed(true)} />}
  </span>
}
