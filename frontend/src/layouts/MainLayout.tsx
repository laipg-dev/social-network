import { Bell, ChevronDown, LogOut, Menu, Search, UsersRound, X } from 'lucide-react'
import { useState, type FormEvent } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link, Outlet, useNavigate } from 'react-router-dom'
import { PrimaryNavigation } from '@/components/navigation/PrimaryNavigation'
import { Avatar } from '@/components/ui/Avatar'
import { Button } from '@/components/ui/Button'
import { Input } from '@/components/ui/Input'
import { Dropdown, DropdownContent, DropdownTrigger } from '@/components/ui/Dropdown'
import { useAuth } from '@/features/auth/hooks/context'
import { profileService } from '@/features/auth/services'
import { useUnreadNotificationCount } from '@/features/notifications/hooks/useNotifications'
import { useNotificationRealtime } from '@/features/notifications/hooks/useNotificationRealtime'

export function MainLayout({ showContextSidebar = true }: { showContextSidebar?: boolean }) {
  const { user, logout } = useAuth()
  useNotificationRealtime(user?.userId)
  const { data: profile } = useQuery({ queryKey: ['profile'], queryFn: profileService.get, enabled: Boolean(user) })
  const unread = useUnreadNotificationCount(Boolean(user))
  const navigate = useNavigate()
  const [mobileOpen, setMobileOpen] = useState(false)
  const [search, setSearch] = useState('')
  const submitSearch = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    const query = search.trim()
    if (query) navigate(`/search?q=${encodeURIComponent(query)}`)
  }

  return <div className="min-h-screen bg-background">
    <header className="sticky top-0 z-30 border-b border-border bg-white/95 backdrop-blur-xl">
      <div className="mx-auto flex h-16 max-w-[1440px] items-center gap-3 px-3 sm:h-[72px] sm:gap-4 sm:px-6 lg:px-8">
        <Button className="lg:hidden" variant="ghost" size="icon" aria-label={mobileOpen ? 'Close navigation' : 'Open navigation'} aria-expanded={mobileOpen} aria-controls="mobile-navigation" onClick={() => setMobileOpen(!mobileOpen)}>{mobileOpen ? <X size={20} /> : <Menu size={20} />}</Button>
        <Link to="/" className="flex shrink-0 items-center gap-2.5" aria-label="Social Network home"><span className="grid size-9 place-items-center rounded-[13px] bg-gradient-to-br from-indigo-500 to-blue-600 text-white shadow-md shadow-indigo-200 sm:size-10"><UsersRound size={21} /></span><span className="hidden text-[17px] font-bold tracking-tight text-slate-900 sm:inline">social<span className="text-primary">.</span></span></Link>
        <form onSubmit={submitSearch} role="search" className="mx-auto hidden w-full max-w-[420px] lg:block"><label className="relative block"><span className="sr-only">Search</span><Search className="absolute left-3.5 top-1/2 -translate-y-1/2 text-muted-foreground" size={18} /><Input value={search} onChange={event => setSearch(event.target.value)} placeholder="Search people, communities..." className="h-11 rounded-full border-transparent bg-slate-100/80 pl-10 shadow-none focus:border-indigo-200 focus:bg-white" /></label></form>
        <div className="ml-auto flex items-center gap-1.5">
          <Button variant="ghost" size="icon" aria-label={unread.data ? `Notifications, ${unread.data.unreadCount} unread` : 'Notifications'} onClick={() => navigate('/notifications')} className="relative"><Bell size={19} />{Boolean(unread.data?.unreadCount) && <span aria-hidden="true" className="absolute right-0 top-0 grid min-w-4 translate-x-1/4 -translate-y-1/4 place-items-center rounded-full bg-rose-600 px-1 text-[10px] font-semibold leading-4 text-white">{unread.data!.unreadCount > 99 ? '99+' : unread.data!.unreadCount}</span>}</Button>
          <Dropdown><DropdownTrigger><Button variant="ghost" className="ml-1 gap-2 px-2" aria-label={`Account menu${user ? ` for ${user.displayName || user.username}` : ''}`}><span className="grid size-8 shrink-0 place-items-center overflow-hidden rounded-full bg-indigo-100 text-sm font-semibold text-indigo-700">{profile?.avatarUrl ? <Avatar src={profile.avatarUrl} alt={profile.displayName || profile.username} className="size-8" /> : (user?.displayName || user?.username || 'A').slice(0, 1).toUpperCase()}</span><span className="hidden max-w-36 truncate text-sm sm:inline">{user?.displayName || user?.username || 'Account'}</span><ChevronDown className="hidden sm:block" size={15} /></Button></DropdownTrigger><DropdownContent>{user && <><Link className="block rounded-lg px-3 py-2 text-sm hover:bg-secondary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring" to="/profile">My profile</Link><button className="flex w-full items-center gap-2 rounded-lg px-3 py-2 text-left text-sm text-rose-600 hover:bg-secondary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring" onClick={() => void logout()}><LogOut size={15}/>Sign out</button></>}</DropdownContent></Dropdown>
        </div>
      </div>
      {mobileOpen && <div id="mobile-navigation" className="border-t border-border bg-white px-3 py-3 sm:px-6 lg:hidden"><PrimaryNavigation mobile onNavigate={() => setMobileOpen(false)} /><form onSubmit={submitSearch} role="search" className="relative mt-3 block"><label><span className="sr-only">Search</span><Search className="absolute left-3.5 top-1/2 -translate-y-1/2 text-muted-foreground" size={18} /><Input value={search} onChange={event => setSearch(event.target.value)} placeholder="Search" className="pl-10" /></label></form></div>}
    </header>
    <div className={`mx-auto grid max-w-[1440px] grid-cols-1 gap-5 px-3 py-5 sm:gap-8 sm:px-6 sm:py-7 lg:px-8 ${showContextSidebar ? 'lg:grid-cols-[210px_minmax(0,1fr)_260px] xl:grid-cols-[220px_minmax(0,1fr)_280px]' : 'lg:grid-cols-[220px_minmax(0,1fr)]'}`}>
      <aside className="hidden lg:block"><div className="sticky top-[96px]"><p className="mb-3 px-3 text-[11px] font-semibold uppercase tracking-[.12em] text-slate-400">Menu</p><PrimaryNavigation /></div></aside>
      <main className="min-w-0"><Outlet /></main>
      {showContextSidebar && <aside className="hidden lg:block"><div className="sticky top-[96px] space-y-4"><section className="rounded-2xl border border-border bg-white p-5 shadow-card"><h2 className="text-sm font-semibold">Your space</h2><p className="mt-2 text-sm leading-6 text-muted-foreground">Your communities and conversations will find a home here.</p><div className="mt-4 h-px bg-border" /><div className="mt-4 flex items-center gap-2 text-xs text-muted-foreground"><span className="size-2 rounded-full bg-emerald-400" />Ready when you are</div></section><p className="px-2 text-[11px] leading-5 text-slate-400">A thoughtful space to connect with your community.</p></div></aside>}
    </div>
  </div>
}
