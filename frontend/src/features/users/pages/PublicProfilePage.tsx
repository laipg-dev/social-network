import { Link, useParams } from 'react-router-dom'
import { ArrowLeft, CalendarDays } from 'lucide-react'
import { Avatar } from '@/components/ui/Avatar'
import { Card } from '@/components/ui/Card'
import { EmptyState } from '@/components/feedback/EmptyState'
import { ErrorState } from '@/components/feedback/ErrorState'
import { usePublicProfile } from '../hooks/useUsers'
import { FriendshipAction } from '@/features/friendships/components/FriendshipAction'
import { FollowBlockActions } from '../components/FollowBlockActions'
import { ReportAction } from '@/features/reports/ReportAction'
import { useAuth } from '@/features/auth/hooks/context'
import { ProfilePosts } from '../components/ProfilePosts'

export function PublicProfilePage() {
  const { userId = '' } = useParams()
  const { user } = useAuth()
  const profile = usePublicProfile(userId)
  if (profile.isLoading) return <p className="p-8 text-center text-sm text-muted-foreground" role="status">Loading profileâ€¦</p>
  if (profile.isError) return <Card className="mx-auto max-w-2xl"><ErrorState message="This profile is unavailable. It may not exist, or access may be restricted." onRetry={() => void profile.refetch()}/></Card>
  if (!profile.data) return <EmptyState title="Profile unavailable" description="This profile could not be found."/>
  const person = profile.data
  const report = person.userId !== user?.userId ? <ReportAction targetType="USER" targetId={person.userId}/> : null
  const name = person.displayName?.trim() || person.username
  return <div className="mx-auto max-w-3xl space-y-5"><Link to="/search" className="inline-flex items-center gap-2 text-sm text-primary"><ArrowLeft size={16}/>Back to people</Link><Card className="overflow-hidden"><div className="h-28 bg-gradient-to-r from-indigo-500 to-blue-500"/><div className="px-6 pb-6"><div className="-mt-10 flex items-end gap-4"><Avatar src={person.avatarUrl ?? undefined} alt={name} className="size-20 border-4 border-white bg-indigo-50"/><div className="pb-1"><h1 className="text-xl font-semibold">{name}</h1><p className="text-sm text-muted-foreground">@{person.username}</p></div></div>{person.bio && <p className="mt-5 whitespace-pre-wrap text-sm leading-6 text-slate-700">{person.bio}</p>}<div className="mt-3">{report}</div><div className="mt-4"><p className="text-xs font-semibold uppercase tracking-wide text-muted-foreground">Follow and block</p><FollowBlockActions userId={person.userId}/></div><div className="mt-3"><p className="text-xs font-semibold uppercase tracking-wide text-muted-foreground">Friendship</p><FriendshipAction userId={person.userId}/></div><div className="mt-4 flex gap-4 text-sm"><Link className="text-primary hover:underline" to={`/users/${person.userId}/followers`}>Followers</Link><Link className="text-primary hover:underline" to={`/users/${person.userId}/following`}>Following</Link></div><div className="mt-5 flex items-center gap-2 border-t border-border pt-4 text-sm text-muted-foreground"><CalendarDays size={16}/>Member since {new Intl.DateTimeFormat(undefined, { month: 'long', year: 'numeric' }).format(new Date(person.createdAt))}</div></div></Card><ProfilePosts key={person.userId} userId={person.userId}/></div>
}
