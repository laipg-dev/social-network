export function resolveUrlAgainstBase(url: string | null | undefined, baseUrl: string): string | undefined {
  if (!url) return undefined
  try {
    return new URL(url, baseUrl).toString()
  } catch {
    return url
  }
}

export function getPostGalleryItemClass(count: number, index: number): string {
  if (count === 1) return 'col-span-2 aspect-[4/3]'
  if ((count === 3 || count === 5) && index === count - 1) return 'col-span-2 aspect-[2/1]'
  return 'aspect-[4/3]'
}

export function createPostGalleryLayout<T>(items: readonly T[]) {
  return items.map((item, index) => ({ item, className: getPostGalleryItemClass(items.length, index) }))
}

export function canRenewMediaUrl(mediaId: string, attemptedMediaId: string | null): boolean {
  return mediaId !== attemptedMediaId
}
