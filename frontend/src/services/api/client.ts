import axios from 'axios'
import type { InternalAxiosRequestConfig } from 'axios'
import { toApiFailure } from './apiError'

function getApiBaseUrl(): string {
  const configuredUrl = import.meta.env.VITE_API_BASE_URL?.trim()
  if (configuredUrl) return configuredUrl
  if (import.meta.env.PROD) {
    throw new Error('VITE_API_BASE_URL must be configured to build the production frontend.')
  }
  return 'http://localhost:5201'
}

export type AccessTokenProvider = () => string | null | undefined | Promise<string | null | undefined>
export type UnauthorizedRecovery = (url: string) => Promise<boolean>
let accessTokenProvider: AccessTokenProvider = () => undefined
let unauthorizedRecovery: UnauthorizedRecovery = async () => false

/** Authentication owns token lifecycle; the API client only asks for a current token. */
export function configureAccessTokenProvider(provider: AccessTokenProvider) {
  accessTokenProvider = provider
}

/** Authentication supplies refresh behavior without making the API client import the auth module. */
export function configureUnauthorizedRecovery(recovery: UnauthorizedRecovery) {
  unauthorizedRecovery = recovery
}

export const apiClient = axios.create({
  baseURL: getApiBaseUrl(),
  headers: { Accept: 'application/json' },
  timeout: 30_000,
})

apiClient.interceptors.request.use(async (config: InternalAxiosRequestConfig) => {
  // Refresh requests must not ask the provider for a token: the provider may be
  // waiting for this same refresh operation to finish.
  if (config.headers.get('x-skip-auth') === 'true') {
    config.headers.delete('Authorization')
    return config
  }
  const token = await accessTokenProvider()
  if (token) config.headers.Authorization = `Bearer ${token}`
  else config.headers.delete('Authorization')
  return config
})

apiClient.interceptors.response.use((response) => response, async (error: unknown) => {
  if (axios.isAxiosError(error) && error.response?.status === 401 && !error.config?.headers?.['x-auth-retried']) {
    const config = error.config
    if (config) {
      const recovered = await unauthorizedRecovery(config.url ?? '')
      if (recovered) {
        config.headers['x-auth-retried'] = 'true'
        const token = await accessTokenProvider()
        if (token) config.headers.Authorization = `Bearer ${token}`
        else config.headers.delete('Authorization')
        return apiClient.request(config)
      }
    }
  }
  return Promise.reject(toApiFailure(error))
})
