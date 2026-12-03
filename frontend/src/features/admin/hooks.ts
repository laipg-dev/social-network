import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { adminService } from './service'

export const adminKeys = {
  roleHistory: (userId: string) => ['admin', 'role-history', userId] as const,
  audit: (page: number, pageSize: number, reportId: string) => ['admin', 'moderation-audit', page, pageSize, reportId] as const,
}

export function useRoleHistory(userId: string, enabled: boolean) {
  return useQuery({ queryKey: adminKeys.roleHistory(userId), queryFn: () => adminService.roleHistory(userId), enabled: enabled && Boolean(userId) })
}

export function useSetModerator() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ userId, isModerator }: { userId: string; isModerator: boolean }) => adminService.setModerator(userId, isModerator),
    onSuccess: async (_response, variables) => { await queryClient.invalidateQueries({ queryKey: adminKeys.roleHistory(variables.userId) }) },
  })
}

export function useModerationAudit(page: number, pageSize: number, reportId: string) {
  return useQuery({ queryKey: adminKeys.audit(page, pageSize, reportId), queryFn: () => adminService.moderationAudit(page, pageSize, reportId) })
}
