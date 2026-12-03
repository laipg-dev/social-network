import { Construction } from 'lucide-react'
import { Card } from '@/components/ui/Card'
import { EmptyState } from '@/components/feedback/EmptyState'
export function FeaturePlaceholder({ title, description }: { title: string; description: string }) { return <Card><EmptyState icon={<Construction size={22} />} title={`${title} is in development`} description={description} /></Card> }
