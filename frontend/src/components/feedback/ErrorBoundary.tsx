import { Component, type ErrorInfo, type PropsWithChildren, type ReactNode } from 'react'
import { ErrorState } from './ErrorState'
interface State { hasError: boolean }
export class ErrorBoundary extends Component<PropsWithChildren, State> {
  state: State = { hasError: false }
  static getDerivedStateFromError(): State { return { hasError: true } }
  componentDidCatch(error: Error, info: ErrorInfo) { console.error('Application rendering error', error, info.componentStack) }
  render(): ReactNode { return this.state.hasError ? <main className="grid min-h-screen place-items-center"><ErrorState message="The application hit an unexpected error. Refresh to try again." /></main> : this.props.children }
}
