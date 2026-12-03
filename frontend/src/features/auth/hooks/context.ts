import { createContext, useContext } from 'react'
import type { AuthUser } from '../types'
export interface AuthValue { user: AuthUser | null; ready: boolean; login: (email: string, password: string) => Promise<void>; logout: () => Promise<void>; setUser: (user: AuthUser | null) => void }
export const AuthContext = createContext<AuthValue | null>(null)
export function useAuth() { const value = useContext(AuthContext); if (!value) throw new Error('useAuth must be used within AuthProvider'); return value }
