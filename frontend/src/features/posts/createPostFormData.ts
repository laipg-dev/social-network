export function buildCreatePostFormData(content: string, visibility: string, images: File[]): FormData {
  const data = new FormData()
  data.append('Content', content)
  data.append('Visibility', visibility)
  for (const image of images) data.append('Images', image)
  return data
}
