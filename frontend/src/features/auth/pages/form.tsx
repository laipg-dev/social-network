import type { PropsWithChildren, ReactNode } from 'react'
import type { ApiFailure } from '@/types/api'
export function Field({ label, error, children }: PropsWithChildren<{label:string;error?:string}>) { return <label className="block space-y-1.5 text-sm font-medium text-slate-700">{label}{children}{error&&<span className="block text-xs font-normal text-rose-600">{error}</span>}</label> }
export function FormAlert({ children }: PropsWithChildren) { return <div role="alert" className="rounded-xl border border-rose-200 bg-rose-50 px-3.5 py-3 text-sm text-rose-700">{children}</div> }
export function ApiFailureMessage(error: unknown) { const failure=error as Partial<ApiFailure>; if (failure.errors) return Object.values(failure.errors).flat().join(' '); return failure.message ?? (error instanceof Error ? error.message : 'Something went wrong. Please try again.') }
export function PasswordPanel({children}:{children:ReactNode}) { return <div className="max-w-xl">{children}</div> }
