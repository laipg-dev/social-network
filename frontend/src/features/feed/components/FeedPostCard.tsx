import { Globe2, UsersRound } from 'lucide-react'
import { Avatar } from '@/components/ui/Avatar'
import { Card } from '@/components/ui/Card'
import type { FeedPost } from '../types'
import { PostReactionControl } from '@/features/reactions/components/PostReactionControl'

function relativeTime(value: string) {
  const time = new Date(value).getTime()
  if (!Number.isFinite(time)) return 'Recently'
  const seconds = Math.max(0, Math.floor((Date.now() - time) / 1000))
  if (seconds < 60) return 'Just now'
  const minutes = Math.floor(seconds / 60)
  if (minutes < 60) return `${minutes}m ago`
  const hours = Math.floor(minutes / 60)
  if (hours < 24) return `${hours}h ago`
  const days = Math.floor(hours / 24)
  if (days < 7) return `${days}d ago`
  return new Intl.DateTimeFormat(undefined, { month: 'short', day: 'numeric', year: new Date(time).getFullYear() < new Date().getFullYear() ? 'numeric' : undefined }).format(time)
}

export function FeedPostCard({ post }: { post: FeedPost }) {
  const name = post.authorDisplayName?.trim() || post.authorUsername || 'Social Network member'
  const visibility = post.visibility.toUpperCase()
  const visibilityLabel = visibility === 'FRIENDS' ? 'Friends' : visibility === 'PRIVATE' ? 'Only me' : 'Public'
  const VisibilityIcon = visibility === 'FRIENDS' ? UsersRound : Globe2

  return <Card className="overflow-hidden">
    <div className="p-5 sm:p-6">
    <article aria-label={`Post by ${name}`}>
      <header className="flex min-w-0 items-center gap-3">
        <Avatar src={post.authorAvatarUrl ?? undefined} alt={name} className="size-11 bg-indigo-50 text-indigo-700" />
        <div className="min-w-0 flex-1">
          <p className="truncate text-sm font-semibold text-slate-900">{name}</p>
          <div className="mt-0.5 flex flex-wrap items-center gap-x-2 text-xs text-muted-foreground">
            {post.authorUsername && <span className="truncate">@{post.authorUsername}</span>}
            {post.authorUsername && <span aria-hidden="true">·</span>}
            <time dateTime={post.createdAt} title={new Date(post.createdAt).toLocaleString()}>{relativeTime(post.createdAt)}</time>
            <span aria-hidden="true">·</span>
            <span className="inline-flex items-center gap-1"><VisibilityIcon size={12}/>{visibilityLabel}</span>
          </div>
        </div>
      </header>
      {post.content ? <p className="mt-4 whitespace-pre-wrap break-words text-sm leading-6 text-slate-700">{post.content}</p> : <p className="mt-4 text-sm italic text-muted-foreground">Shared a post</p>}
      {post.media && post.media.length > 0 && <div className="mt-4 grid grid-cols-2 gap-2 sm:grid-cols-3">{post.media.map(media => media.url ? <img key={media.id} src={media.url} alt="Post attachment" className="max-h-72 w-full rounded-xl object-cover" loading="lazy"/> : <div key={media.id} className="grid min-h-24 place-items-center rounded-xl bg-slate-50 text-xs text-muted-foreground">Image unavailable</div>)}</div>}
      {post.communityId && <p className="mt-4 border-t border-border pt-3 text-xs text-muted-foreground">Community post</p>}
    </article>
    </div>
    <PostReactionControl postId={post.id}/>
  </Card>
}
