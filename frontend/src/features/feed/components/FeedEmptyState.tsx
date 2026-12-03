import { MessageCircle } from 'lucide-react'
import { EmptyState } from '@/components/feedback/EmptyState'

export function FeedEmptyState() {
  return <EmptyState icon={<MessageCircle size={22}/>} title="Your feed is quiet for now" description="There are no posts available to show. Check back later for updates from your network." />
}
