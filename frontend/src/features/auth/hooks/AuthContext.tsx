import { useEffect, useMemo, useState, type PropsWithChildren } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { authService, profileService } from '../services'
import { clearSession, getAccessToken, refreshSession, saveSession, setSessionExpiredHandler, storedRefreshToken } from '../services/session'
import { disconnectRealtimeConnections } from '@/services/signalr/realtime'
import { AuthContext, type AuthValue } from './context'
import type { AuthUser } from '../types'
function roleFromToken(): AuthUser['globalRole'] {
  try {
    const token = getAccessToken()
    if (!token) return 'USER'
    const payload = JSON.parse(atob(token.split('.')[1].replace(/-/g, '+').replace(/_/g, '/'))) as { role?: string | string[] }
    const roles = Array.isArray(payload.role) ? payload.role : [payload.role]
    if (roles.some(role => role?.toLowerCase() === 'admin')) return 'ADMIN'
    if (roles.some(role => role?.toLowerCase() === 'moderator')) return 'MODERATOR'
  } catch { /* Invalid tokens will be rejected by the API. */ }
  return undefined
}
export function AuthProvider({ children }: PropsWithChildren) {
  const [user, setUser] = useState<AuthUser | null>(null)
  const [ready, setReady] = useState(false)
  const queryClient = useQueryClient()
  useEffect(() => { setSessionExpiredHandler(() => { setUser(null); void disconnectRealtimeConnections(); void queryClient.cancelQueries(); queryClient.clear() }) }, [queryClient])
  useEffect(() => { let active = true; void (async () => { if (storedRefreshToken() && await refreshSession() && active) { const profile = await queryClient.fetchQuery({ queryKey: ['profile'], queryFn: profileService.get }).catch(() => null); if (profile && active) setUser({ userId: profile.userId, email: profile.email, username: profile.username, displayName: profile.displayName, globalRole: roleFromToken() }) } if (active) setReady(true) })(); return () => { active = false } }, [queryClient])
  const value = useMemo<AuthValue>(() => ({ user, ready, setUser, login: async (email, password) => { const auth = await authService.login(email, password); saveSession(auth); setUser({ userId: auth.userId, email: auth.email, username: auth.username, displayName: auth.displayName, globalRole: roleFromToken() }); await queryClient.invalidateQueries({ queryKey: ['profile'] }) }, logout: async () => { const token = storedRefreshToken(); clearSession(); setUser(null); queryClient.clear(); await disconnectRealtimeConnections(); try { await authService.logout(token) } catch { /* local session is already cleared */ } } }), [user, ready, queryClient])
  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}
