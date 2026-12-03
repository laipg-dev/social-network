export interface AuthUser { userId: string; email: string; username: string; displayName: string | null; globalRole?: 'USER' | 'MODERATOR' | 'ADMIN' }
export interface AuthResponse extends AuthUser { accessToken: string; refreshToken: string }
export interface RegistrationResponse { message: string; email: string }
export interface ActionTokenResponse { message: string; developmentToken: string | null }
export interface Profile { userId: string; email: string; username: string; displayName: string | null; bio: string | null; avatarUrl: string | null; coverUrl: string | null; dateOfBirth: string | null; isEmailVerified: boolean }
export interface UpdateProfileRequest { username: string; displayName: string | null; bio: string | null; avatarUrl: string | null; coverUrl: string | null; dateOfBirth: string | null }
