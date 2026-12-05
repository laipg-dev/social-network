import { apiClient } from '@/services/api/client'
import { resolveUrlAgainstBase } from '@/features/posts/mediaPresentation'

/** Resolve API-origin media paths against the API host, not the frontend host. */
export function resolveMediaUrl(url: string | null | undefined): string | undefined {
  if (!url) return undefined
  return resolveUrlAgainstBase(url, apiClient.defaults.baseURL ?? window.location.origin)
}
