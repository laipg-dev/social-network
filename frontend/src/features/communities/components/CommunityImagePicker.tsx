import { useEffect, useRef, useState, type ChangeEvent } from 'react'
import { ImagePlus, X } from 'lucide-react'
import { Button } from '@/components/ui/Button'
import { resolveMediaUrl } from '@/utils/mediaUrl'

const MAX_COMMUNITY_IMAGE_SIZE = 5 * 1024 * 1024
const acceptedTypes = 'image/jpeg,image/png,image/webp,image/gif'
const acceptedExtensions = new Set(['.jpg', '.jpeg', '.png', '.webp', '.gif'])

export function CommunityImagePicker({ label, currentUrl, file, aspect = 'square', onChange }: {
  label: string
  currentUrl?: string | null
  file: File | null
  aspect?: 'square' | 'cover'
  onChange: (file: File | null) => void
}) {
  const input = useRef<HTMLInputElement>(null)
  const [preview, setPreview] = useState<string | null>(null)
  const [error, setError] = useState('')

  useEffect(() => {
    if (!file) { setPreview(null); return }
    const url = URL.createObjectURL(file)
    setPreview(url)
    return () => URL.revokeObjectURL(url)
  }, [file])

  const select = (event: ChangeEvent<HTMLInputElement>) => {
    const next = event.currentTarget.files?.[0]
    event.currentTarget.value = ''
    if (!next) return
    const extension = next.name.slice(next.name.lastIndexOf('.')).toLowerCase()
    if (!acceptedExtensions.has(extension) || !acceptedTypes.split(',').includes(next.type)) {
      setError('Choose a JPG, PNG, WEBP, or GIF image.')
      return
    }
    if (next.size <= 0 || next.size > MAX_COMMUNITY_IMAGE_SIZE) {
      setError('The image must be 5 MB or smaller.')
      return
    }
    setError('')
    onChange(next)
  }

  const source = preview ?? resolveMediaUrl(currentUrl)
  return <div className="space-y-2">
    <div className="flex items-center justify-between gap-2"><p className="text-sm font-medium">{label}</p>{file && <Button type="button" size="sm" variant="ghost" onClick={() => { setError(''); onChange(null) }}><X size={15}/>Remove</Button>}</div>
    <div className={`relative overflow-hidden rounded-xl border border-dashed border-border bg-slate-50 ${aspect === 'cover' ? 'aspect-[3/1]' : 'aspect-square max-w-40'}`}>
      {source ? <img src={source} alt={`${label} preview`} className="size-full object-cover" /> : <div className="grid size-full place-items-center text-center text-xs text-muted-foreground"><ImagePlus className="mx-auto mb-1" size={22}/><span>No image selected</span></div>}
    </div>
    <Button type="button" size="sm" variant="outline" onClick={() => input.current?.click()}><ImagePlus size={15}/>{file || currentUrl ? 'Change image' : 'Choose image'}</Button>
    <input ref={input} type="file" accept={acceptedTypes} className="sr-only" onChange={select} />
    {error && <p role="alert" className="text-xs text-rose-600">{error}</p>}
  </div>
}
