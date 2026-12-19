import assert from 'node:assert/strict'
import test from 'node:test'
import { canCreateRoomMessage, canReactToRoomMessage } from '../src/features/rooms/utils/messagePermissions.ts'

test('TEXT room allows sending without MESSAGE_SEND', () => {
  assert.equal(canCreateRoomMessage('TEXT', []), true)
})

test('ANNOUNCEMENT room requires effective MESSAGE_SEND allow', () => {
  assert.equal(canCreateRoomMessage('ANNOUNCEMENT', []), false)
  assert.equal(canCreateRoomMessage('ANNOUNCEMENT', ['MESSAGE_SEND']), true)
})

test('VOICE room does not allow ordinary messages', () => {
  assert.equal(canCreateRoomMessage('VOICE', ['MESSAGE_SEND']), false)
})

test('ordinary members can react in visible message rooms without MESSAGE_SEND', () => {
  assert.equal(canReactToRoomMessage('TEXT'), true)
  assert.equal(canReactToRoomMessage('ANNOUNCEMENT'), true)
  assert.equal(canReactToRoomMessage('VOICE'), false)
})
