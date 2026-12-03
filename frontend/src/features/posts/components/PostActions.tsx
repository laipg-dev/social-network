import { Link } from 'react-router-dom'
import { Button } from '@/components/ui/Button'
import type { Post } from '../types'
import { BookmarkButton } from '@/features/bookmarks/BookmarkButton'
import { ReportAction } from '@/features/reports/ReportAction'

export function PostActions({ post, currentUserId, onEdit, onDelete, showDetailsLink = true }: { post: Post; currentUserId?: string; onEdit: (post: Post) => void; onDelete: (post: Post) => void; showDetailsLink?: boolean }) {
  const isAuthor = Boolean(currentUserId && currentUserId === post.authorId)
  return <div className="flex flex-wrap items-center gap-2 border-t border-border px-5 py-3 sm:px-6">{showDetailsLink && <Link to={`/posts/${post.id}`} className="mr-auto text-xs font-semibold text-primary hover:text-indigo-700">View details</Link>}<BookmarkButton postId={post.id}/>{!isAuthor && <ReportAction targetType="POST" targetId={post.id}/ >}{isAuthor && <><Button variant="outline" size="sm" onClick={() => onEdit(post)}>Edit</Button><Button variant="outline" size="sm" className="text-rose-600" onClick={() => onDelete(post)}>Delete</Button></>}</div>
}
