import { apiClient } from '@/services/api/client'
import type { ReportDetail, ReportPage, ReportStatus, ReportTargetType } from './types'

export interface ReportFilters { status?: ReportStatus | ''; targetType?: ReportTargetType | ''; page: number; pageSize: number }
export const moderationService = {
  list: (filters: ReportFilters) => apiClient.get<ReportPage>('/api/moderation/reports', { params: filters }).then(r => r.data),
  detail: (id: string) => apiClient.get<ReportDetail>(`/api/moderation/reports/${encodeURIComponent(id)}`).then(r => r.data),
  assign: (id: string) => apiClient.patch(`/api/moderation/reports/${encodeURIComponent(id)}/assign`, { moderatorId: null }),
  status: (id: string, status: ReportStatus, resolutionDetails?: string) => apiClient.patch(`/api/moderation/reports/${encodeURIComponent(id)}/status`, { status, resolutionDetails }),
  note: (id: string, note: string) => apiClient.post(`/api/moderation/reports/${encodeURIComponent(id)}/notes`, { note }),
  action: (id: string, actionType: 'QUARANTINE' | 'RESTORE' | 'WARN' | 'SUSPEND' | 'REINSTATE', reason: string, durationHours?: number) => apiClient.post(`/api/moderation/reports/${encodeURIComponent(id)}/actions`, { actionType, reason, durationHours }),
}
