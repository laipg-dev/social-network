export type ReportStatus = 'PENDING' | 'UNDER_REVIEW' | 'ESCALATED' | 'RESOLVED' | 'DISMISSED'
export type ReportTargetType = 'USER' | 'POST' | 'COMMENT' | 'ROOM_MESSAGE' | 'DIRECT_MESSAGE'
export interface ModerationReport { id: string; targetType: ReportTargetType; targetId: string; reason: string; description?: string | null; status: ReportStatus; assignedModeratorId?: string | null; resolutionDetails?: string | null; createdAt: string; updatedAt: string }
export interface ModerationAction { id: string; moderatorId: string; actionType: string; note?: string | null; previousState?: string | null; newState?: string | null; createdAt: string }
export interface ReportPage { rows: ModerationReport[]; page: number; pageSize: number; total: number }
export interface ReportDetail { report: ModerationReport; targetContent: string | null; actions: ModerationAction[] }
