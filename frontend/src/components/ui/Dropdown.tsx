import type { PropsWithChildren } from 'react'
/** Native details/summary keeps this lightweight and keyboard accessible. */
export function Dropdown({ children }: PropsWithChildren) { return <details className="relative">{children}</details> }
export function DropdownTrigger({ children }: PropsWithChildren) { return <summary className="list-none [&::-webkit-details-marker]:hidden">{children}</summary> }
export function DropdownContent({ children }: PropsWithChildren) { return <div className="absolute right-0 top-full z-20 mt-2 min-w-48 rounded-xl border border-border bg-white p-2 shadow-lg">{children}</div> }
