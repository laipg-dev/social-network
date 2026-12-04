import { useMutation, useQueryClient, type InfiniteData } from '@tanstack/react-query'
import { feedQueryKey } from '@/features/feed/hooks/useFeed'
import type { FeedPage } from '@/features/feed/types'
import { ApiFailureMessage } from '@/features/auth/pages/form'
import { postService } from '../services/postService'
import type { CreatePostInput, Post, UpdatePostInput } from '../types'
import { profilePostsQueryRoot } from '@/features/users/hooks/profilePostsQuery'

export const postDetailKey = (id: string) => ['post', id] as const

export function useCreatePost() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (input: CreatePostInput) => postService.create(input),
    onSuccess: async post => {
      client.setQueryData(postDetailKey(post.id), post)
      await client.invalidateQueries({ queryKey: feedQueryKey })
      await client.invalidateQueries({ queryKey: profilePostsQueryRoot })
    },
  })
}

export function useUpdatePost() {
  const client = useQueryClient()
  const syncPost = (updated: Post) => {
    client.setQueriesData<InfiniteData<FeedPage>>({ queryKey: feedQueryKey }, existing => existing && ({
      ...existing,
      pages: existing.pages.map(page => ({ ...page, items: page.items.map(item => item.id === updated.id ? updated : item) })),
    }))
    client.setQueryData<Post>(postDetailKey(updated.id), updated)
  }
  return useMutation({
    mutationFn: async ({ id, input }: { id: string; input: UpdatePostInput }) => {
      await postService.update(id, input)
      try {
        for (const file of input.images) await postService.addMedia(id, file)
        for (const mediaId of input.removeMediaIds) await postService.deleteMedia(id, mediaId)
      } catch (failure) {
        throw new Error(`Post text and visibility were saved, but one or more media operations failed. Review the latest media list before retrying; some requested changes may already have completed. ${ApiFailureMessage(failure)}`)
      }
      return postService.getDetail(id)
    },
    onSuccess: async updated => {
      syncPost(updated)
      await client.invalidateQueries({ queryKey: profilePostsQueryRoot })
    },
    onError: async (_failure, variables) => {
      const latest = await postService.getDetail(variables.id).catch(() => null)
      if (latest) syncPost(latest)
      else await client.invalidateQueries({ queryKey: postDetailKey(variables.id) })
    },
  })
}

export function useDeletePost() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (id: string) => postService.delete(id),
    onError: async (_failure, id) => {
      await client.invalidateQueries({ queryKey: feedQueryKey })
      await client.invalidateQueries({ queryKey: postDetailKey(id) })
    },
    onSuccess: async (_result, id) => {
      client.setQueriesData<InfiniteData<FeedPage>>({ queryKey: feedQueryKey }, existing => existing && ({
        ...existing,
        pages: existing.pages.map(page => ({
          ...page,
          items: page.items.filter(item => item.id !== id),
          totalCount: Math.max(0, page.totalCount - 1),
          totalPages: Math.max(0, Math.ceil(Math.max(0, page.totalCount - 1) / page.pageSize)),
        })),
      }))
      client.removeQueries({ queryKey: postDetailKey(id) })
      await client.invalidateQueries({ queryKey: feedQueryKey })
      await client.invalidateQueries({ queryKey: profilePostsQueryRoot })
    },
  })
}
