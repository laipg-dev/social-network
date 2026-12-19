export function canCreateRoomMessage(roomType: string, permissions: readonly string[]): boolean {
  if (roomType === 'TEXT') return true
  return roomType === 'ANNOUNCEMENT' && permissions.includes('MESSAGE_SEND')
}

export function canReactToRoomMessage(roomType: string): boolean {
  return roomType === 'TEXT' || roomType === 'ANNOUNCEMENT'
}
