export type NotificationItem = {
  id: string
  actorId: string | null
  type: string
  title: string | null
  content: string | null
  referenceId: string | null
  referenceType: string | null
  isRead: boolean
  createdAtUtc: string
  readAtUtc: string | null
}

export type NotificationPage = {
  items: NotificationItem[]
  page: number
  pageSize: number
  totalCount: number
  unreadCount: number
}

export type UnreadCount = { unreadCount: number }
