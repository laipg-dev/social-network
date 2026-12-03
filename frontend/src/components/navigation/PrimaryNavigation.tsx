import { Ban, Bell, Bookmark, ClipboardList, Flag, Home, MessageCircle, ShieldCheck, Users, UsersRound, UserRound } from 'lucide-react'
import { NavLink } from 'react-router-dom'
import { useAuth } from '@/features/auth/hooks/context'

const links = [
  { to: '/', label: 'Home', icon: Home, end: true },
  { to: '/friends', label: 'Friends', icon: UsersRound },
  { to: '/bookmarks', label: 'Saved posts', icon: Bookmark },
  { to: '/communities', label: 'Communities', icon: Users },
  { to: '/messages', label: 'Messages', icon: MessageCircle },
  { to: '/notifications', label: 'Notifications', icon: Bell },
  { to: '/reports', label: 'My reports', icon: ClipboardList },
  { to: '/profile', label: 'Profile', icon: UserRound },
  { to: '/profile/blocked', label: 'Blocked people', icon: Ban },
]

export function PrimaryNavigation({ mobile = false, onNavigate }: { mobile?: boolean; onNavigate?: () => void }) {
  const { user } = useAuth()
  const visibleLinks = user?.globalRole === 'ADMIN'
    ? [...links, { to: '/moderation/reports', label: 'Moderation', icon: Flag }, { to: '/admin', label: 'Administration', icon: ShieldCheck }]
    : user?.globalRole === 'MODERATOR' ? [...links, { to: '/moderation/reports', label: 'Moderation', icon: Flag }] : links
  return <nav aria-label="Main navigation" className={mobile ? 'flex gap-1 overflow-x-auto pb-1' : 'space-y-1'}>{visibleLinks.map(({ to, label, icon: Icon, end }) => <NavLink key={to} to={to} end={end} onClick={onNavigate} className={({ isActive }) => `flex items-center gap-3 rounded-xl px-3 py-2.5 text-sm font-medium transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring ${isActive ? 'bg-primary/8 text-primary' : 'text-muted-foreground hover:bg-secondary hover:text-foreground'} ${mobile ? 'shrink-0' : ''}`}><Icon size={19} strokeWidth={1.8} /><span>{label}</span></NavLink>)}</nav>
}
