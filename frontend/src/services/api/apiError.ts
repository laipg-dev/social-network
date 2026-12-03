import axios from 'axios'
import type { ApiErrorResponse, ApiFailure } from '@/types/api'

export function toApiFailure(error: unknown): ApiFailure {
  if (axios.isAxiosError<ApiErrorResponse>(error)) {
    const body = error.response?.data
    return {
      status: body?.status ?? error.response?.status ?? 0,
      code: body?.code ?? 'NETWORK_ERROR',
      message: body?.message ?? error.message ?? 'The request could not be completed.',
      errors: body?.errors,
      traceId: body?.traceId,
    }
  }
  return { status: 0, code: 'UNKNOWN_ERROR', message: error instanceof Error ? error.message : 'An unexpected error occurred.' }
}
