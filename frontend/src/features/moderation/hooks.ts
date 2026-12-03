import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { moderationService, type ReportFilters } from './service'

export const moderationKeys = { all: ['moderation-reports'] as const, list: (filters: ReportFilters) => ['moderation-reports', 'list', filters] as const, detail: (id: string) => ['moderation-reports', 'detail', id] as const }
export function useReportList(filters: ReportFilters) { return useQuery({ queryKey: moderationKeys.list(filters), queryFn: () => moderationService.list(filters) }) }
export function useReportDetail(id: string) { return useQuery({ queryKey: moderationKeys.detail(id), queryFn: () => moderationService.detail(id), enabled: Boolean(id) }) }
function useModerationMutation<TVariables>(id: string, mutationFn: (variables: TVariables) => Promise<unknown>) {
  const client = useQueryClient()
  return useMutation({ mutationFn, onSuccess: async () => { await Promise.all([client.invalidateQueries({ queryKey: moderationKeys.all }), client.invalidateQueries({ queryKey: moderationKeys.detail(id) })]) } })
}
export function useModerationMutations(id: string) {
  return {
    assign: useModerationMutation(id, () => moderationService.assign(id)),
    status: useModerationMutation(id, (input: { status: Parameters<typeof moderationService.status>[1]; resolutionDetails?: string }) => moderationService.status(id, input.status, input.resolutionDetails)),
    note: useModerationMutation(id, (note: string) => moderationService.note(id, note)),
    action: useModerationMutation(id, (input: { action: 'QUARANTINE' | 'RESTORE' | 'WARN' | 'SUSPEND' | 'REINSTATE'; reason: string; durationHours?: number }) => moderationService.action(id, input.action, input.reason, input.durationHours)),
  }
}
