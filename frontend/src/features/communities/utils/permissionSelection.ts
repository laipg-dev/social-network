import type { CommunityPermission } from '../types'

export interface PermissionSelectionResult {
  codes: string[]
  message: string
  error: string
}

export function togglePermissionSelection(
  currentCodes: string[],
  code: string,
  checked: boolean,
  catalog: CommunityPermission[],
): PermissionSelectionResult {
  const permissions = new Map(catalog.map(permission => [permission.code, permission]))
  const selected = new Set(currentCodes)

  if (!checked) {
    const removed = new Set([code])
    let changed = true
    while (changed) {
      changed = false
      for (const selectedCode of selected) {
        const permission = permissions.get(selectedCode)
        if (permission?.requiredPermissionCodes.some(required => removed.has(required))) {
          selected.delete(selectedCode)
          removed.add(selectedCode)
          changed = true
        }
      }
    }

    selected.delete(code)
    const dependents = [...removed].filter(item => item !== code)
    return {
      codes: [...selected],
      message: dependents.length
        ? `Removed ${dependents.join(', ')} because they require ${code}.`
        : '',
      error: '',
    }
  }

  const addWithRequirements = (requiredCode: string, visiting: Set<string>): string | null => {
    if (selected.has(requiredCode)) return null
    if (visiting.has(requiredCode)) return `Permission dependency cycle detected at ${requiredCode}.`
    const permission = permissions.get(requiredCode)
    if (!permission) return `Required permission ${requiredCode} is not available in the catalog.`

    const nextVisiting = new Set(visiting).add(requiredCode)
    for (const dependency of permission.requiredPermissionCodes) {
      const error = addWithRequirements(dependency, nextVisiting)
      if (error) return error
    }
    selected.add(requiredCode)
    return null
  }

  const error = addWithRequirements(code, new Set())
  if (error) return { codes: currentCodes, message: '', error }

  for (const selectedCode of selected) {
    if (selectedCode === code) continue
    const candidate = permissions.get(code)
    const existing = permissions.get(selectedCode)
    if (candidate?.conflictingPermissionCodes.includes(selectedCode)
      || existing?.conflictingPermissionCodes.includes(code)) {
      return {
        codes: currentCodes,
        message: '',
        error: `${code} conflicts with ${selectedCode}; select only one.`,
      }
    }
  }

  const addedRequirements = [...selected].filter(item => !currentCodes.includes(item) && item !== code)
  return {
    codes: [...selected],
    message: addedRequirements.length
      ? `Also selected required permission(s): ${addedRequirements.join(', ')}.`
      : '',
    error: '',
  }
}

export function validatePermissionSelection(
  codes: string[],
  catalog: CommunityPermission[],
): string[] {
  const permissions = new Map(catalog.map(permission => [permission.code, permission]))
  const selected = new Set(codes)
  const errors: string[] = []

  for (const code of selected) {
    const permission = permissions.get(code)
    if (!permission) {
      errors.push(`Permission ${code} is not available in the catalog.`)
      continue
    }
    for (const requiredCode of permission.requiredPermissionCodes) {
      if (!selected.has(requiredCode)) errors.push(`${code} requires ${requiredCode}.`)
    }
    for (const conflictingCode of permission.conflictingPermissionCodes) {
      if (selected.has(conflictingCode)) {
        errors.push(`${code} conflicts with ${conflictingCode}; select only one.`)
      }
    }
  }

  return [...new Set(errors)]
}
