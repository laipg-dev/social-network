import { Outlet } from 'react-router-dom'
import { PrivateCallCenter } from '@/features/voice-calls/components/PrivateCallCenter'
import { useAuth } from '@/features/auth/hooks/context'

/** Keeps private call notifications mounted across authenticated page layouts. */
export function AuthenticatedCallLayout() {
  const { user } = useAuth()
  return <>
    {user && <PrivateCallCenter />}
    <Outlet />
  </>
}
