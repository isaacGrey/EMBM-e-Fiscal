import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Button, Card, ErrorState, Field, LoadingState, Select, Table } from '@/components/ui'
import { api, errorMessage, manilaTimestamp } from '@/lib/account-api'
import './connect.css'

type Decision = 'Approved' | 'Declined'
type Request = { id: string; status: 'Pending' | Decision; requestedAt: string; reviewedAt: string | null;
  company: string; companyCode: string; connector: string; category: string; canApprove: boolean }
const path = '/vendor/onboarding/integration-requests'
const queryKey = ['vendor-integration-requests']

export function VendorIntegrationRequests() {
  const [status, setStatus] = useState<Request['status']>('Pending')
  const cache = useQueryClient()
  const requests = useQuery({ queryKey: [...queryKey, status], queryFn: () => api<{ items: Request[] }>(path + '?status=' + status),
    refetchInterval: 15_000, retry: false })
  const review = useMutation({
    mutationFn: ({ row, decision }: { row: Request; decision: Decision }) => api(path + '/' + row.id + '/decision', 'POST',
      { status: decision, requestedAt: row.requestedAt }),
    onSettled: () => cache.invalidateQueries({ queryKey }),
  })
  return <Card className="workspace-card connect-stack">
    <div className="connect-grid"><Field id="vendor-integration-status" label="Request status">
      <Select id="vendor-integration-status" value={status} disabled={review.isPending}
        onChange={event => { setStatus(event.target.value as Request['status']); review.reset() }}>
        <option value="Pending">Pending approval</option><option>Approved</option><option>Declined</option>
      </Select>
    </Field></div>
    {review.error && <ErrorState>{errorMessage(review.error)}</ErrorState>}
    {review.isSuccess && <p role="status">Integration request {review.variables.decision.toLowerCase()}.</p>}
    {requests.isPending ? <LoadingState label="Loading integration requests…" /> : requests.isError ? <ErrorState>{errorMessage(requests.error)}</ErrorState> :
      !requests.data.items.length ? <p>No {status.toLowerCase()} integration requests.</p> :
        <div className="connect-table" role="region" aria-label="Integration requests" tabIndex={0}><Table>
          <thead><tr><th>Company</th><th>Integration</th><th>Requested</th><th>{status === 'Pending' ? 'Review' : 'Reviewed'}</th></tr></thead>
          <tbody>{requests.data.items.map(row => <tr key={row.id}>
            <td><strong>{row.company}</strong><br />{row.companyCode}</td>
            <td>{row.connector}<br />{row.category}</td>
            <td>{manilaTimestamp.format(new Date(row.requestedAt))}</td>
            <td>{status === 'Pending' ? <div className="connect-actions">
              <Button disabled={review.isPending || !row.canApprove} onClick={() => review.mutate({ row, decision: 'Approved' })}>
                Approve<span className="sr-only"> {row.connector} for {row.company}</span></Button>
              <Button variant="light" disabled={review.isPending} onClick={() => review.mutate({ row, decision: 'Declined' })}>
                Decline<span className="sr-only"> {row.connector} for {row.company}</span></Button>
              {!row.canApprove && <small>The connector is unavailable.</small>}
            </div> : row.reviewedAt && manilaTimestamp.format(new Date(row.reviewedAt))}</td>
          </tr>)}</tbody>
        </Table></div>}
  </Card>
}
