import { Navigate, Outlet, useLocation } from 'react-router-dom'
import { useAuth } from '../hooks/context'
import { LoadingIndicator } from '@/components/feedback/LoadingIndicator'
export function ProtectedRoute() { const { user, ready } = useAuth(); const location = useLocation(); if (!ready) return <LoadingIndicator />; return user ? <Outlet /> : <Navigate to="/auth/login" replace state={{ from: location }} /> }
export function GuestRoute() { const { user, ready } = useAuth(); if (!ready) return <LoadingIndicator />; return user ? <Navigate to="/" replace /> : <Outlet /> }
export function ModeratorRoute() { const { user, ready } = useAuth(); const location = useLocation(); if (!ready) return <LoadingIndicator />; if (!user) return <Navigate to="/auth/login" replace state={{ from: location }} />; if (user.globalRole !== 'MODERATOR' && user.globalRole !== 'ADMIN') return <Navigate to="/" replace />; return <Outlet /> }
export function AdminRoute() { const { user, ready } = useAuth(); const location = useLocation(); if (!ready) return <LoadingIndicator />; if (!user) return <Navigate to="/auth/login" replace state={{ from: location }} />; if (user.globalRole !== 'ADMIN') return <Navigate to="/" replace />; return <Outlet /> }
