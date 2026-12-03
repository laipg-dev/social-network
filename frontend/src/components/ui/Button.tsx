import { forwardRef, type ButtonHTMLAttributes } from 'react'
import { cn } from '@/utils/cn'

type ButtonProps = ButtonHTMLAttributes<HTMLButtonElement> & { variant?: 'primary' | 'secondary' | 'ghost' | 'outline'; size?: 'sm' | 'md' | 'icon' }
export const Button = forwardRef<HTMLButtonElement, ButtonProps>(function Button({ className, variant = 'primary', size = 'md', ...props }, ref) {
  const variants = { primary: 'bg-primary text-white hover:bg-primary/90 shadow-sm', secondary: 'bg-secondary text-foreground hover:bg-secondary/75', ghost: 'bg-transparent text-muted-foreground hover:bg-secondary hover:text-foreground', outline: 'border border-border bg-white text-foreground hover:bg-secondary' }
  const sizes = { sm: 'h-9 px-3 text-sm', md: 'h-11 px-4 text-sm', icon: 'size-10 p-0' }
  return <button ref={ref} className={cn('inline-flex items-center justify-center gap-2 rounded-xl font-medium transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-2 disabled:pointer-events-none disabled:opacity-50', variants[variant], sizes[size], className)} {...props} />
})
