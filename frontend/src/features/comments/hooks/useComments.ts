import { useInfiniteQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { commentService } from '../services/commentService'

export const commentsKey = (postId: string) => ['comments', postId] as const

export function useComments(postId: string) {
  const client = useQueryClient()
  const query = useInfiniteQuery({
    queryKey: commentsKey(postId),
    queryFn: ({ pageParam }) => commentService.getForPost(postId, pageParam),
    initialPageParam: 1,
    getNextPageParam: lastPage => lastPage.page < lastPage.totalPages ? lastPage.page + 1 : undefined,
    enabled: Boolean(postId),
  })
  const create = useMutation({ mutationFn: (content: string) => commentService.create(postId, content), onSuccess: () => client.invalidateQueries({ queryKey: commentsKey(postId) }) })
  const update = useMutation({ mutationFn: ({ id, content }: { id: string; content: string }) => commentService.update(id, content), onSuccess: () => client.invalidateQueries({ queryKey: commentsKey(postId) }) })
  const remove = useMutation({ mutationFn: (id: string) => commentService.delete(id), onSuccess: () => client.invalidateQueries({ queryKey: commentsKey(postId) }) })
  return { query, create, update, remove }
}
