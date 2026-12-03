import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useNavigate, useParams } from 'react-router-dom'
import { Card } from '@/components/ui/Card'
import { ErrorState } from '@/components/feedback/ErrorState'
import { FeedSkeleton } from '@/features/feed/components/FeedSkeleton'
import { useAuth } from '@/features/auth/hooks/context'
import type { Post } from '../types'
import { postService } from '../services/postService'
import { postDetailKey } from '../hooks/usePostMutations'
import { PostDetail } from '../components/PostDetail'
import { EditPostDialog } from '../components/EditPostDialog'
import { DeletePostDialog } from '../components/DeletePostDialog'

export function PostDetailPage() {
  const { postId = '' } = useParams()
  const navigate = useNavigate()
  const { user } = useAuth()
  const [editingPost, setEditingPost] = useState<Post | null>(null)
  const [deletingPost, setDeletingPost] = useState<Post | null>(null)
  const query = useQuery({ queryKey: postDetailKey(postId), queryFn: () => postService.getDetail(postId), enabled: Boolean(postId) })
  if (query.isPending) return <FeedSkeleton/>
  if (query.isError || !query.data) return <div className="mx-auto max-w-3xl"><Card><ErrorState message="This post is unavailable or you don’t have permission to view it." onRetry={() => void query.refetch()}/></Card></div>
  return <><PostDetail post={query.data} currentUserId={user?.userId} onEdit={setEditingPost} onDelete={setDeletingPost}/><EditPostDialog post={editingPost} onClose={() => setEditingPost(null)}/><DeletePostDialog post={deletingPost} onClose={() => setDeletingPost(null)} onDeleted={() => navigate('/', { replace: true })}/></>
}
