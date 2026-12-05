import { useEffect, useRef, useState } from 'react'
import { resolveMediaUrl } from '@/utils/mediaUrl'
import { canRenewMediaUrl } from '../mediaPresentation'
import { postService } from '../services/postService'
import type { PostMedia } from '../types'

export function PostMediaImage({ postId, media, alt, className }: {
  postId: string
  media: PostMedia
  alt: string
  className: string
}) {
  const source = resolveMediaUrl(media.url)
  const [currentSource, setCurrentSource] = useState(source)
  const [unavailable, setUnavailable] = useState(false)
  const [loaded, setLoaded] = useState(false)
  const [refreshing, setRefreshing] = useState(false)
  const attemptedRenewalFor = useRef<string | null>(null)

  useEffect(() => {
    setCurrentSource(source)
    setUnavailable(false)
    setLoaded(false)
    setRefreshing(false)
    attemptedRenewalFor.current = null
  }, [source, media.id])

  const refresh = async () => {
    if (!canRenewMediaUrl(media.id, attemptedRenewalFor.current) || unavailable) {
      setUnavailable(true)
      return
    }
    attemptedRenewalFor.current = media.id
    setRefreshing(true)
    try {
      const latest = await postService.getMedia(postId)
      const renewed = latest.find(item => item.id === media.id)
      const renewedSource = resolveMediaUrl(renewed?.url)
      if (renewedSource && renewedSource !== currentSource) {
        setLoaded(false)
        setCurrentSource(renewedSource)
      } else setUnavailable(true)
    } catch {
      setUnavailable(true)
    } finally {
      setRefreshing(false)
    }
  }

  if (!currentSource || unavailable) return <div role="img" aria-label={alt} className={`grid min-h-24 place-items-center rounded-xl bg-slate-50 text-xs text-muted-foreground ${className}`}>Image unavailable</div>
  return <div className={`relative min-w-0 overflow-hidden rounded-xl bg-slate-100 ${className}`}>
    {!loaded && <div role="status" className="absolute inset-0 grid animate-pulse place-items-center text-xs text-muted-foreground">{refreshing ? 'Refreshing image…' : 'Loading image…'}</div>}
    <img src={currentSource} alt={alt} loading="lazy" onLoad={() => setLoaded(true)} onError={() => void refresh()} className={`absolute inset-0 size-full object-contain transition-opacity ${loaded ? 'opacity-100' : 'opacity-0'}`} />
  </div>
}
