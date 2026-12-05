import type { PostMedia } from '../types'
import { createPostGalleryLayout } from '../mediaPresentation'
import { PostMediaImage } from './PostMediaImage'

export function PostMediaGallery({ postId, media }: { postId: string; media: PostMedia[] }) {
  if (!media.length) return null
  return <div role="group" aria-label="Post images" className="mt-4 grid grid-cols-2 gap-2">
    {createPostGalleryLayout(media).map(({ item, className }) => <PostMediaImage
      key={item.id}
      postId={postId}
      media={item}
      alt="Post attachment"
      className={className}
    />)}
  </div>
}
