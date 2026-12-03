import { apiClient } from '@/services/api/client'
import type { ReportTargetType } from './ReportAction'

export type UserReport = { id: string; targetType: ReportTargetType; targetId: string; reason: string; status: string; createdAt: string; updatedAt: string }
export type UserReportPage = { rows: UserReport[]; page: number; pageSize: number; total: number }
export const userReportService = {
  list: (page: number, pageSize = 25) => apiClient.get<UserReportPage>('/api/reports/my', { params: { page, pageSize } }).then(r => r.data),
  detail: (id: string) => apiClient.get<UserReport>(`/api/reports/my/${encodeURIComponent(id)}`).then(r => r.data),
}
