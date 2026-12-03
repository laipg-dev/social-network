import { useQuery } from '@tanstack/react-query'
import { userReportService } from './service'
export const userReportKeys = { all: ['user-reports'] as const, list: (page: number) => ['user-reports', page] as const, detail: (id: string) => ['user-reports', 'detail', id] as const }
export function useUserReports(page: number) { return useQuery({ queryKey: userReportKeys.list(page), queryFn: () => userReportService.list(page), }) }
export function useUserReport(id: string) { return useQuery({ queryKey: userReportKeys.detail(id), queryFn: () => userReportService.detail(id), enabled: Boolean(id) }) }
