import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { reactionService } from '../services/reactionService'
import type { ReactionType } from '../types'

export const postReactionKey = (postId: string) => ['post-reaction', postId] as const

export function usePostReaction(postId: string) {
  const client = useQueryClient()
  const query = useQuery({ queryKey: postReactionKey(postId), queryFn: () => reactionService.getPost(postId), enabled: Boolean(postId) })
  const set = useMutation({
    mutationFn: (type: ReactionType) => reactionService.setPost(postId, type),
    onSuccess: summary => client.setQueryData(postReactionKey(postId), summary),
    onError: () => client.invalidateQueries({ queryKey: postReactionKey(postId) }),
  })
  const remove = useMutation({
    mutationFn: () => reactionService.removePost(postId),
    onSuccess: summary => client.setQueryData(postReactionKey(postId), summary),
    onError: () => client.invalidateQueries({ queryKey: postReactionKey(postId) }),
  })
  return { query, set, remove }
}
