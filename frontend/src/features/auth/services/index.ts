import { apiClient } from '@/services/api/client'
import type { ActionTokenResponse, AuthResponse, Profile, RegistrationResponse, UpdateProfileRequest } from '../types'
export const authService = {
  login: (email: string, password: string) => apiClient.post<AuthResponse>('/api/auth/login', { email, password }).then((r) => r.data),
  register: (body: { email: string; username: string; password: string; displayName: string | null }) => apiClient.post<RegistrationResponse>('/api/auth/register', body).then((r) => r.data),
  refresh: (refreshToken: string) => apiClient.post<AuthResponse>('/api/auth/refresh', { refreshToken }).then((r) => r.data),
  logout: (refreshToken: string | null) => refreshToken ? apiClient.post('/api/auth/logout', { refreshToken }) : Promise.resolve(),
  verifyRequest: (email: string) => apiClient.post<ActionTokenResponse>('/api/auth/email-verification/request', { email }).then((r) => r.data),
  verify: (email: string, code: string) => apiClient.post('/api/auth/email-verification/confirm', { email, code }),
  changePassword: (currentPassword: string, newPassword: string) => apiClient.post('/api/auth/password/change', { currentPassword, newPassword }),
  requestPasswordReset: (email: string) => apiClient.post<ActionTokenResponse>('/api/auth/password-reset/request', { email }).then((r) => r.data),
  resetPassword: (token: string, password: string) => apiClient.post('/api/auth/password-reset/confirm', { token, password }),
}
export const profileService = {
  get: () => apiClient.get<Profile>('/api/profile').then((r) => r.data),
  update: (body: UpdateProfileRequest) => apiClient.put<Profile>('/api/profile', body).then((r) => r.data),
  uploadAvatar: (file: File) => { const data = new FormData(); data.append('avatar', file); return apiClient.post<Profile>('/api/profile/avatar', data).then((r) => r.data) },
}
