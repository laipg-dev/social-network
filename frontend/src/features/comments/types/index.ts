export interface Comment {
  id: string
  postId: string
  authorId: string
  parentCommentId: string | null
  content: string
  status: string
  createdAt: string
  updatedAt: string | null
  replies: Comment[]
}

export interface CommentPage {
  items: Comment[]
  page: number
  pageSize: number
  totalCount: number
  totalPages: number
}
