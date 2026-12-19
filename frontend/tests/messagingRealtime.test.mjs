import assert from 'node:assert/strict'
import test from 'node:test'
import { markConversationAsRead, updateConversationForRealtimeMessage, upsertRealtimeDirectMessage } from '../src/features/messaging/utils/realtimeCache.ts'

const summary = overrides => ({
  id: 'conversation-1',
  otherUserId: 'other-user',
  otherUsername: 'other',
  otherDisplayName: 'Other Person',
  lastMessage: 'previous',
  lastMessageAt: '2025-01-01T00:00:00Z',
  unreadCount: 2,
  type: 'DIRECT',
  name: null,
  memberCount: 2,
  ...overrides,
})

const message = overrides => ({
  id: 'message-new',
  conversationId: 'conversation-1',
  senderId: 'other-user',
  senderUsername: 'other',
  senderName: 'Other Person',
  content: 'new message',
  createdAt: '2025-01-02T00:00:00Z',
  updatedAt: null,
  deletedAt: null,
  ...overrides,
})

test('incoming conversation event updates latest preview and increments only its unread count', () => {
  const updated = updateConversationForRealtimeMessage(
    summary(),
    { content: 'new message', createdAt: '2025-01-02T00:00:00Z', senderId: 'other-user' },
    'current-user',
    false,
  )

  assert.equal(updated.lastMessage, 'new message')
  assert.equal(updated.lastMessageAt, '2025-01-02T00:00:00Z')
  assert.equal(updated.unreadCount, 3)
})

test('open conversation stays read and own messages do not increment unread count', () => {
  const incomingWhileOpen = updateConversationForRealtimeMessage(
    summary(),
    { content: 'incoming', createdAt: null, senderId: 'other-user' },
    'current-user',
    true,
  )
  const ownMessage = updateConversationForRealtimeMessage(
    summary(),
    { content: 'sent', createdAt: null, senderId: 'current-user' },
    'current-user',
    false,
  )

  assert.equal(incomingWhileOpen.unreadCount, 0)
  assert.equal(ownMessage.unreadCount, 2)
  assert.equal(markConversationAsRead(summary()).unreadCount, 0)
})

test('realtime direct messages merge once into the newest page without changing its cursor', () => {
  const older = message({ id: 'message-old', createdAt: '2025-01-01T00:00:00Z', content: 'old' })
  const cache = { pages: [{ items: [older], nextCursor: 'older-cursor' }], pageParams: [null] }

  const updated = upsertRealtimeDirectMessage(cache, message())
  const duplicate = upsertRealtimeDirectMessage(updated, message())

  assert.deepEqual(duplicate.pages[0].items.map(item => item.id), ['message-new', 'message-old'])
  assert.equal(duplicate.pages[0].nextCursor, 'older-cursor')
  assert.equal(duplicate.pages[0].items.filter(item => item.id === 'message-new').length, 1)
})
