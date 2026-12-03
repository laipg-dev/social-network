import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Flag } from 'lucide-react'
import { apiClient } from '@/services/api/client'
import { Button } from '@/components/ui/Button'
import { Dialog } from '@/components/ui/Dialog'
import { Input } from '@/components/ui/Input'
import { Textarea } from '@/components/ui/Textarea'
import { ApiFailureMessage } from '@/features/auth/pages/form'

export type ReportTargetType = 'USER' | 'POST' | 'COMMENT' | 'ROOM_MESSAGE' | 'DIRECT_MESSAGE'
export function ReportAction({ targetType, targetId }: { targetType: ReportTargetType; targetId: string }) {
  const queryClient = useQueryClient()
  const [open, setOpen] = useState(false)
  const [reason, setReason] = useState('')
  const [description, setDescription] = useState('')
  const [error, setError] = useState('')
  const [submitted, setSubmitted] = useState(false)
  const submit = useMutation({ mutationFn: () => apiClient.post('/api/reports', { targetType, targetId, reason: reason.trim(), description: description.trim() || null }), onSuccess: async () => { await queryClient.invalidateQueries({ queryKey: ['user-reports'] }) } })
  const close = () => { if (!submit.isPending) setOpen(false) }
  return <><span className="inline-flex items-center gap-2">{submitted && <span role="status" className="text-xs text-emerald-700">Report submitted.</span>}<Button variant="outline" size="sm" onClick={() => { setSubmitted(false); setError(''); setOpen(true) }}><Flag size={15}/>Report</Button></span><Dialog open={open} onClose={close} title={`Report ${targetType === 'USER' ? 'person' : 'content'}`}><form className="space-y-3" onSubmit={event => { event.preventDefault(); if (submit.isPending) return; setError(''); submit.mutate(undefined, { onSuccess: () => { setSubmitted(true); setOpen(false); setReason(''); setDescription('') }, onError: e => setError(ApiFailureMessage(e)) }) }}><p className="text-sm text-muted-foreground">Reports are reviewed by the moderation team. Do not include sensitive personal information.</p><label className="block text-sm font-medium">Reason<Input required maxLength={100} value={reason} onChange={e => setReason(e.target.value)} placeholder="Briefly describe the concern"/><span className="text-xs text-muted-foreground">Required, up to 100 characters.</span></label><label className="block text-sm font-medium">Details (optional)<Textarea maxLength={2000} rows={4} value={description} onChange={e => setDescription(e.target.value)}/><span className="text-xs text-muted-foreground">Up to 2,000 characters.</span></label>{error && <p role="alert" className="text-sm text-rose-700">{error}</p>}<div className="flex flex-wrap justify-end gap-2"><Button type="button" variant="outline" onClick={close}>Cancel</Button><Button disabled={!reason.trim() || reason.trim().length > 100 || description.length > 2000 || submit.isPending}>{submit.isPending ? 'Submitting…' : 'Submit report'}</Button></div></form></Dialog></>
}
