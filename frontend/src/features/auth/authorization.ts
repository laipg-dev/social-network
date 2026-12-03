/** Roles are only for presentation decisions. Backend policies remain authoritative. */
export type GlobalRole = 'USER' | 'MODERATOR' | 'ADMIN'
export function hasAnyRole(roles: readonly string[] | null | undefined, allowed: readonly GlobalRole[]) {
  return Boolean(roles?.some((role) => allowed.includes(role.toUpperCase() as GlobalRole)))
}
