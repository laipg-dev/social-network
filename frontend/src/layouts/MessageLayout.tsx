import { Outlet, useLocation, useNavigate } from 'react-router-dom'
import { ConversationList } from '@/features/messaging/components/ConversationList'
export function MessageLayout() {
  const location = useLocation(); const navigate = useNavigate()
  return <main className="mx-auto h-[calc(100dvh-104px)] max-w-[1440px] px-3 py-4 sm:h-[calc(100dvh-128px)] sm:px-6 sm:py-7 lg:px-8"><div className="grid h-full min-h-0 overflow-hidden rounded-2xl border border-border bg-white shadow-card lg:grid-cols-[320px_minmax(0,1fr)]"><ConversationList onCreate={() => navigate('/messages?new=1')}/><section className={`${location.pathname === '/messages' || location.pathname === '/messages/' ? 'hidden lg:flex' : 'flex'} min-h-0 min-w-0 flex-col p-4 sm:p-6`}><Outlet/></section></div></main>
}
