export const reactionTypes = ['LIKE', 'LOVE', 'HAHA', 'WOW', 'SAD', 'ANGRY'] as const
export type ReactionType = typeof reactionTypes[number]

export interface PostReactionSummary {
  postId: string
  currentUserReaction: ReactionType | null
  counts: Record<string, number>
  totalCount: number
}
