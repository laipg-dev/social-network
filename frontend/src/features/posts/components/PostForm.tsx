import { useEffect, useRef, useState, type ChangeEvent, type FormEvent } from 'react'
import { ImagePlus, X } from 'lucide-react'
import { Button } from '@/components/ui/Button'
import { Textarea } from '@/components/ui/Textarea'
import { FormAlert, ApiFailureMessage } from '@/features/auth/pages/form'
import type { Post, PostFormInput } from '../types'
import { PostMediaImage } from './PostMediaImage'
import { appendImagesWithinLimit, filterSupportedImages, MAX_POST_IMAGES, removeImageAt } from '../imageSelection'

const acceptedTypes = 'image/jpeg,image/png,image/webp,image/gif'

export function PostForm({ initialPost, communityId, busy, submitLabel, onCancel, onSubmit }: {
  initialPost?: Post
  communityId?: string
  busy: boolean
  submitLabel: string
  onCancel: () => void
  onSubmit: (input: PostFormInput) => Promise<void>
}) {
  const [content, setContent] = useState(initialPost?.content ?? '')
  const isCommunityPost = Boolean(communityId || initialPost?.communityId)
  const [visibility, setVisibility] = useState(isCommunityPost ? 'PUBLIC' : initialPost?.visibility ?? 'PUBLIC')
  const [images, setImages] = useState<File[]>([])
  const [removedMediaIds, setRemovedMediaIds] = useState<string[]>([])
  const [previews, setPreviews] = useState<string[]>([])
  const [error, setError] = useState('')
  const existingMedia = initialPost?.media ?? []
  const mediaKey = existingMedia.map(media => media.id).join(',')
  const previousMediaKey = useRef(mediaKey)
  const remainingMediaCount = existingMedia.filter(media => !removedMediaIds.includes(media.id)).length
  const nextMediaPosition = existingMedia.reduce((max, media) => Math.max(max, media.position), -1) + 1
  const uploadSlotsBeforeRemoval = initialPost ? Math.min(Math.max(0, MAX_POST_IMAGES - existingMedia.length), Math.max(0, MAX_POST_IMAGES - nextMediaPosition)) : MAX_POST_IMAGES

  const addImages = (event: ChangeEvent<HTMLInputElement>) => {
    const input = event.currentTarget
    const selectedFiles = Array.from(input.files ?? [])
    const filtered = filterSupportedImages(selectedFiles)
    const result = appendImagesWithinLimit(images, filtered.images, uploadSlotsBeforeRemoval)
    setImages(result.images)
    const errors = []
    if (filtered.rejectedCount > 0) errors.push('Images must be matching JPG, PNG, WEBP, or GIF files no larger than 10 MB each.')
    if (result.rejectedCount > 0) errors.push(`Only ${Math.max(0, uploadSlotsBeforeRemoval - images.length)} more image(s) can be added. Posts allow up to ${MAX_POST_IMAGES} images total.`)
    setError(errors.join(' '))
    // Clear the native input so the same file can be selected again after removal.
    input.value = ''
  }

  useEffect(() => {
    if (previousMediaKey.current !== mediaKey) {
      previousMediaKey.current = mediaKey
      setRemovedMediaIds([])
      setImages([])
    }
  }, [mediaKey])

  useEffect(() => {
    const urls = images.map(file => URL.createObjectURL(file))
    setPreviews(urls)
    return () => urls.forEach(url => URL.revokeObjectURL(url))
  }, [images])

  const submit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    setError('')
    if (!initialPost && !content.trim() && images.length === 0) {
      setError('Write something or attach at least one image.')
      return
    }
    if (content.length > 10000) {
      setError('Post text must be 10,000 characters or fewer.')
      return
    }
    if (images.length + remainingMediaCount > MAX_POST_IMAGES) {
      setError(`A post can contain up to ${MAX_POST_IMAGES} images. Remove ${images.length + remainingMediaCount - MAX_POST_IMAGES} image(s) or choose fewer new files.`)
      return
    }
    if (images.length > uploadSlotsBeforeRemoval) {
      setError(`You can add up to ${uploadSlotsBeforeRemoval} image(s) before removing existing images. Save removals first, then add new images.`)
      return
    }
    const invalid = filterSupportedImages(images).rejectedCount > 0
    if (invalid) {
      setError('Images must be matching JPG, PNG, WEBP, or GIF files no larger than 10 MB each.')
      return
    }
    if (removedMediaIds.length > 0 && !window.confirm(`Remove ${removedMediaIds.length} existing image${removedMediaIds.length === 1 ? '' : 's'} when you save?`)) return
    try { await onSubmit({ content, visibility: isCommunityPost ? 'PUBLIC' : visibility, images, removeMediaIds: removedMediaIds, communityId }) } catch (failure) { setError(ApiFailureMessage(failure)) }
  }

  return <form className="space-y-4" onSubmit={event => void submit(event)}>
    <div><label htmlFor="post-content" className="mb-1.5 block text-sm font-medium">What would you like to share?</label><Textarea id="post-content" value={content} maxLength={10000} onChange={event => setContent(event.target.value)} placeholder="Share an update with your community…" autoFocus disabled={busy}/><div className="mt-1 text-right text-xs text-muted-foreground">{content.length}/10,000</div></div>
    <div className="grid gap-4 sm:grid-cols-[minmax(0,1fr)_auto] sm:items-end">
      {!isCommunityPost && <div><label htmlFor="post-visibility" className="mb-1.5 block text-sm font-medium">Who can see this?</label><select id="post-visibility" value={visibility} onChange={event => setVisibility(event.target.value)} disabled={busy} className="h-11 w-full rounded-xl border border-border bg-white px-3 text-sm outline-none focus:border-primary focus:ring-2 focus:ring-primary/15"><option value="PUBLIC">Public</option><option value="FRIENDS">Friends</option><option value="PRIVATE">Only me</option></select></div>}
      <label className="inline-flex h-11 cursor-pointer items-center justify-center gap-2 rounded-xl border border-border px-3 text-sm font-medium hover:bg-secondary focus-within:ring-2 focus-within:ring-ring"><ImagePlus size={17}/>Add images<input type="file" multiple accept={acceptedTypes} className="sr-only" disabled={busy} onChange={addImages}/></label>
    </div>
    {initialPost && <section aria-label="Existing post images" className="space-y-2"><h3 className="text-sm font-medium">Existing images</h3>{existingMedia.length ? <div className="grid grid-cols-2 gap-2 sm:grid-cols-3">{existingMedia.map(media => <div key={media.id} className={`overflow-hidden rounded-xl border ${removedMediaIds.includes(media.id) ? 'border-rose-300 opacity-50' : 'border-border'}`}><PostMediaImage postId={initialPost.id} media={media} alt="Existing post attachment" className="h-32"/>{removedMediaIds.includes(media.id) ? <div className="flex flex-col items-center gap-2 p-2"><p className="text-xs text-rose-700">Will be removed on save</p><Button type="button" size="sm" variant="outline" disabled={busy} onClick={() => setRemovedMediaIds(current => current.filter(id => id !== media.id))}>Keep image</Button></div> : <div className="flex justify-center p-2"><Button type="button" size="icon" variant="outline" aria-label="Remove image" title="Remove image" disabled={busy} className="size-8 bg-white" onClick={() => setRemovedMediaIds(current => [...current, media.id])}><X size={15}/></Button></div>}</div>)}</div> : <p className="text-xs text-muted-foreground">This post has no images.</p>}</section>}
    {images.length > 0 && <section aria-label="Selected new images" className="space-y-2"><div className="flex items-center justify-between gap-2"><h3 className="text-sm font-medium">New images ({images.length})</h3><Button type="button" size="sm" variant="outline" disabled={busy} onClick={() => setImages([])}>Clear selection</Button></div><div className="grid grid-cols-2 gap-2 sm:grid-cols-3">{images.map((file, index) => <div key={`${file.name}-${file.size}-${file.lastModified}-${index}`} className="overflow-hidden rounded-xl border border-border"><img src={previews[index]} alt={`Preview of ${file.name}`} className="h-32 w-full object-cover"/><p className="truncate px-2 py-1.5 text-xs text-muted-foreground" title={file.name}>{file.name}</p><div className="flex justify-center p-2"><Button type="button" size="icon" variant="outline" aria-label={`Remove ${file.name}`} title={`Remove ${file.name}`} disabled={busy} className="size-8 bg-white" onClick={() => setImages(current => removeImageAt(current, index))}><X size={15}/></Button></div></div>)}</div></section>}
    <p className="text-xs text-muted-foreground">{remainingMediaCount + images.length} of 5 images after saving. {initialPost ? `Up to ${uploadSlotsBeforeRemoval} new image(s) can be uploaded before removals are applied.` : 'Existing images stay until you remove them and save.'}</p>
    {error && <FormAlert>{error}</FormAlert>}
    <div className="flex justify-end gap-2"><Button type="button" variant="outline" onClick={onCancel} disabled={busy}>Cancel</Button><Button type="submit" disabled={busy}>{busy ? (images.length ? 'Uploading…' : 'Saving…') : submitLabel}</Button></div>
  </form>
}
