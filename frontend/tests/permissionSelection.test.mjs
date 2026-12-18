import assert from 'node:assert/strict'
import test from 'node:test'
import { togglePermissionSelection, validatePermissionSelection } from '../src/features/communities/utils/permissionSelection.ts'

const catalog = [
  { id: 'view', code: 'ROOM_VIEW', description: null, category: 'Rooms', requiredPermissionCodes: [], conflictingPermissionCodes: [], includedPermissionCodes: [], includedByPermissionCodes: [], overlappingPermissionCodes: [], isEnforced: true },
  { id: 'create', code: 'ROOM_CREATE', description: null, category: 'Rooms', requiredPermissionCodes: ['ROOM_VIEW'], conflictingPermissionCodes: [], includedPermissionCodes: [], includedByPermissionCodes: [], overlappingPermissionCodes: [], isEnforced: true },
  { id: 'text', code: 'MODE_TEXT', description: null, category: 'Rooms', requiredPermissionCodes: [], conflictingPermissionCodes: ['MODE_VOICE'], includedPermissionCodes: [], includedByPermissionCodes: [], overlappingPermissionCodes: [], isEnforced: true },
  { id: 'voice', code: 'MODE_VOICE', description: null, category: 'Rooms', requiredPermissionCodes: [], conflictingPermissionCodes: ['MODE_TEXT'], includedPermissionCodes: [], includedByPermissionCodes: [], overlappingPermissionCodes: [], isEnforced: true },
]

test('automatically selects required permissions and removes dependent selections together', () => {
  const selected = togglePermissionSelection([], 'ROOM_CREATE', true, catalog)

  assert.deepEqual(new Set(selected.codes), new Set(['ROOM_CREATE', 'ROOM_VIEW']))
  assert.match(selected.message, /ROOM_VIEW/)

  const deselected = togglePermissionSelection(selected.codes, 'ROOM_VIEW', false, catalog)
  assert.deepEqual(deselected.codes, [])
  assert.match(deselected.message, /ROOM_CREATE/)
})

test('rejects selecting conflicting permissions and validates manually supplied combinations', () => {
  const selected = togglePermissionSelection(['MODE_TEXT'], 'MODE_VOICE', true, catalog)

  assert.match(selected.error, /conflicts/)
  assert.deepEqual(selected.codes, ['MODE_TEXT'])
  assert.ok(validatePermissionSelection(['ROOM_CREATE'], catalog).some(error => error.includes('ROOM_VIEW')))
  assert.ok(validatePermissionSelection(['MODE_TEXT', 'MODE_VOICE'], catalog).some(error => error.includes('conflicts')))
})
