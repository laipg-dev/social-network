import assert from 'node:assert/strict'
import test from 'node:test'
import { applyMessageReaction, removeMessageFromPages, updateMessageReactionInPages, upsertMessageInPages } from '../src/features/rooms/utils/messageReactions.ts'

const makeMessage = (overrides = {}) => ({
  id: 'message-1',
  roomId: 'room-1',
  senderId: 'sender-1',
  content: 'hello',
  replyToMessageId: null,
  createdAt: '2025-01-01T00:00:00Z',
  updatedAt: null,
  reactions: {},
  attachmentIds: [],
  myReaction: null,
  ...overrides,
})

const makePages = message => ({
  pages: [{ items: [message], nextCursor: null }],
  pageParams: [null],
})

test('liking increments the aggregate and sets the viewer state', () => {
  const updated = applyMessageReaction(makeMessage({ reactions: { LIKE: 2 } }), 'LIKE')
  assert.equal(updated.myReaction, 'LIKE')
  assert.equal(updated.reactions.LIKE, 3)
})

test('unliking decrements the aggregate and clears the viewer state', () => {
  const updated = applyMessageReaction(makeMessage({ myReaction: 'LIKE', reactions: { LIKE: 3 } }), null)
  assert.equal(updated.myReaction, null)
  assert.equal(updated.reactions.LIKE, 2)
})

test('repeating the current reaction is idempotent', () => {
  const message = makeMessage({ myReaction: 'LIKE', reactions: { LIKE: 3 } })
  assert.equal(applyMessageReaction(message, 'LIKE'), message)
})

test('rollback reverses only the viewer reaction and preserves intervening likes', () => {
  const initial = makeMessage({ reactions: { LIKE: 1 } })
  const optimistic = applyMessageReaction(initial, 'LIKE')
  const afterOtherViewerLikes = {
    ...optimistic,
    reactions: { LIKE: optimistic.reactions.LIKE + 1 },
  }
  const pages = makePages(afterOtherViewerLikes)
  const rolledBack = updateMessageReactionInPages(pages, initial.id, initial.myReaction)
  assert.equal(rolledBack.pages[0].items[0].myReaction, null)
  assert.equal(rolledBack.pages[0].items[0].reactions.LIKE, 2)
})

test('new messages are merged once at the head without changing page cursors', () => {
  const older = makeMessage({ id: 'old', createdAt: '2025-01-01T00:00:00Z' })
  const latest = makeMessage({ id: 'latest', createdAt: '2025-01-02T00:00:00Z' })
  const pages = { pages: [{ items: [older], nextCursor: 'older-cursor' }], pageParams: [null] }

  const withLatest = upsertMessageInPages(pages, latest)
  const withDuplicate = upsertMessageInPages(withLatest, latest)

  assert.deepEqual(withDuplicate.pages[0].items.map(message => message.id), ['latest', 'old'])
  assert.equal(withDuplicate.pages[0].nextCursor, 'older-cursor')
  assert.equal(withDuplicate.pages[0].items.filter(message => message.id === 'latest').length, 1)
})

test('messages with the same timestamp use their identifiers as a stable tie-breaker', () => {
  const pages = makePages(makeMessage({ id: '00000000-0000-0000-0000-000000000001' }))
  const simultaneous = makeMessage({
    id: '00000000-0000-0000-0000-000000000002',
    createdAt: pages.pages[0].items[0].createdAt,
  })

  const updated = upsertMessageInPages(pages, simultaneous)

  assert.deepEqual(updated.pages[0].items.map(message => message.id), [
    '00000000-0000-0000-0000-000000000002',
    '00000000-0000-0000-0000-000000000001',
  ])
})

test('deleting a message removes it across loaded pages without altering unaffected pages', () => {
  const first = makeMessage({ id: 'first' })
  const second = makeMessage({ id: 'second' })
  const pages = {
    pages: [{ items: [first], nextCursor: 'older' }, { items: [second], nextCursor: null }],
    pageParams: [null, 'older'],
  }

  const remaining = removeMessageFromPages(pages, second.id)

  assert.deepEqual(remaining.pages.map(page => page.items.map(message => message.id)), [['first'], []])
  assert.equal(remaining.pages[0], pages.pages[0])
})
