export const MAX_POST_IMAGES = 5
export const MAX_POST_IMAGE_SIZE = 10 * 1024 * 1024

const supportedImageTypes: Record<string, readonly string[]> = {
  'image/jpeg': ['.jpg', '.jpeg'],
  'image/png': ['.png'],
  'image/webp': ['.webp'],
  'image/gif': ['.gif'],
}

export function filterSupportedImages<T extends { type: string; size: number; name: string }>(incoming: readonly T[]) {
  const images = incoming.filter(file => {
    const extensions = supportedImageTypes[file.type]
    const extension = file.name.slice(file.name.lastIndexOf('.')).toLowerCase()
    return Boolean(extensions?.includes(extension)) && file.size > 0 && file.size <= MAX_POST_IMAGE_SIZE
  })
  return { images, rejectedCount: incoming.length - images.length }
}

export function appendImagesWithinLimit<T>(current: readonly T[], incoming: readonly T[], maxCount: number) {
  const slots = Math.max(0, maxCount - current.length)
  const accepted = incoming.slice(0, slots)
  return {
    images: [...current, ...accepted],
    rejectedCount: incoming.length - accepted.length,
  }
}

export function removeImageAt<T>(images: readonly T[], index: number): T[] {
  return images.filter((_, currentIndex) => currentIndex !== index)
}
