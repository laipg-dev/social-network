export interface ApiErrorResponse {
  status: number
  code: string
  message: string
  errors?: Record<string, string[]>
  traceId?: string
}

export interface ApiFailure {
  status: number
  code: string
  message: string
  errors?: Record<string, string[]>
  traceId?: string
}
