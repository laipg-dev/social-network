export function buildCreatePostFormData(content: string, visibility: string, images: File[], communityId?: string): FormData {
  const data = new FormData()
  data.append('Content', content)
  data.append('Visibility', visibility)
  if (communityId) data.append('CommunityId', communityId)
  for (const image of images) data.append('Images', image)
  return data
}
