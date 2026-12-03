import { ErrorState } from '@/components/feedback/ErrorState'

export function FeedErrorState({ onRetry }: { onRetry: () => void }) {
  return <ErrorState message="We couldn’t load your feed. Check your connection and try again." onRetry={onRetry}/>
}
