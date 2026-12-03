import { useQuery } from '@tanstack/react-query'
import { Dialog } from '@/components/ui/Dialog'
import { FormAlert } from '@/features/auth/pages/form'
import { postDetailKey } from '../hooks/usePostMutations'
import { postService } from '../services/postService'
import { PostForm } from './PostForm'
import { useUpdatePost } from '../hooks/usePostMutations'
import type { Post } from '../types'

export function EditPostDialog({ post, onClose }: { post: Post | null; onClose: () => void }) {
  const update = useUpdatePost()
  const detail = useQuery({ queryKey: postDetailKey(post?.id ?? ''), queryFn: () => postService.getDetail(post!.id), enabled: Boolean(post) })
  const editablePost = detail.data
  return <Dialog open={Boolean(post)} title="Edit post" onClose={onClose}>{post && (detail.isPending || (detail.isFetching && !update.isPending) ? <p role="status" className="py-5 text-center text-sm text-muted-foreground">Loading post and images…</p> : detail.isError && !editablePost ? <div className="space-y-4"><FormAlert>Post details and existing images could not be loaded, so editing is unavailable. Retry before making changes.</FormAlert><button type="button" className="text-sm font-medium text-primary" onClick={() => void detail.refetch()}>Retry loading post</button></div> : editablePost && <PostForm initialPost={editablePost} busy={update.isPending} submitLabel="Save changes" onCancel={onClose} onSubmit={async input => { await update.mutateAsync({ id: post.id, input }); onClose() }}/>)}</Dialog>
}
