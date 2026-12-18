import assert from 'node:assert/strict'
import test from 'node:test'
import { canCreateRoomMessage } from '../src/features/rooms/utils/messagePermissions.ts'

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
