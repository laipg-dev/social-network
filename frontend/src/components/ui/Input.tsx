import { forwardRef, type InputHTMLAttributes } from 'react'
import { cn } from '@/utils/cn'
export const Input = forwardRef<HTMLInputElement, InputHTMLAttributes<HTMLInputElement>>(function Input({ className, ...props }, ref) {
  return <input ref={ref} className={cn('flex h-11 w-full rounded-xl border border-border bg-white px-3.5 text-sm text-foreground shadow-sm outline-none placeholder:text-muted-foreground focus:border-primary focus:ring-2 focus:ring-primary/15 disabled:opacity-50', className)} {...props} />
})
