import { apiClient, configureAccessTokenProvider, configureUnauthorizedRecovery } from '@/services/api/client'
import type { AuthResponse } from '../types'

let accessToken: string | null = null
let refreshInFlight: Promise<boolean> | null = null
let onSessionExpired: (() => void) | null = null
const refreshKey = 'social.refreshToken'
export const getAccessToken = () => accessToken
export async function getRealtimeAccessToken() {
  if (!accessToken) { await refreshSession(); return accessToken }
  try {
    const payload = JSON.parse(atob(accessToken.split('.')[1].replace(/-/g, '+').replace(/_/g, '/'))) as { exp?: number }
    if (typeof payload.exp === 'number' && payload.exp * 1000 < Date.now() + 30_000) await refreshSession()
  } catch { /* Let the Hub validate malformed tokens and preserve normal auth handling. */ }
  return accessToken
}
export const setSessionExpiredHandler = (handler: () => void) => { onSessionExpired = handler }
configureAccessTokenProvider(getAccessToken)

export function saveSession(auth: AuthResponse) {
  accessToken = auth.accessToken
  sessionStorage.setItem(refreshKey, auth.refreshToken)
}
export function clearSession() { accessToken = null; sessionStorage.removeItem(refreshKey) }
export function storedRefreshToken() { return sessionStorage.getItem(refreshKey) }

export async function refreshSession(): Promise<boolean> {
  if (!refreshInFlight) {
    const refreshToken = storedRefreshToken()
    if (!refreshToken) return false
    refreshInFlight = apiClient.post<AuthResponse>('/api/auth/refresh', { refreshToken }, { headers: { 'x-skip-auth': 'true' } })
      .then(({ data }) => { saveSession(data); return true })
      .catch(() => { clearSession(); onSessionExpired?.(); return false })
      .finally(() => { refreshInFlight = null })
  }
  return refreshInFlight
}

export async function recoverFromUnauthorized(url: string) {
  if (/\/api\/auth\/(login|register|refresh|logout)/.test(url)) return false
  return refreshSession()
}

configureUnauthorizedRecovery(recoverFromUnauthorized)
