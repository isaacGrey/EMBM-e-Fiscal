import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { Button, Card, ErrorState, Field, Input, LoadingState, Table } from '@/components/ui'
import { api, errorMessage, manilaDate, manilaTimestamp } from '@/lib/account-api'
import { documentsRoot, type DocumentType } from '@/lib/document-api'

type AuditPage = { hasMore: boolean; items: { id: number; at: string; actor: string; action: string; branch: string | null;
  documentId: string | null; documentNumber: string | null; documentType: DocumentType | null; endpoint: string | null }[] }

export function CompanyAudit({ base, grants }: { base: string; grants: string[] }) {
  const [period, setPeriod] = useState({ from: manilaDate(), through: manilaDate() })
  const [page, setPage] = useState(1)
  const path = base + '/reports/audit?' + new URLSearchParams({ ...period, page: String(page) })
  const query = useQuery({ queryKey: ['company-audit', path], queryFn: () => api<AuditPage>(path), retry: false })
  const permissions = { SalesOrder: 'SalesOrder.View', SalesInvoice: 'Invoice.View', CreditMemo: 'CreditMemo.View' }
  return <Card className="workspace-card workspace-stack">
    <h2>Company audit trail</h2>
    <div className="form-grid">
      <Field id="audit-from" label="From date"><Input id="audit-from" type="date" value={period.from}
        onChange={event => { setPeriod({ ...period, from: event.target.value }); setPage(1) }} /></Field>
      <Field id="audit-through" label="Through date"><Input id="audit-through" type="date" value={period.through}
        onChange={event => { setPeriod({ ...period, through: event.target.value }); setPage(1) }} /></Field>
    </div>
    {query.isPending ? <LoadingState /> : query.isError ? <ErrorState>{errorMessage(query.error)}</ErrorState> : <>
      {grants.includes('Documents.Export') && <div><a className="text-link" href={'/api' + path + '&export=true'} download>Export this page as Excel</a></div>}
      {query.data.items.length ? <Table aria-label="Company audit trail">
        <thead><tr>{['Time · Manila', 'User', 'Action', 'Branch', 'Transaction'].map(label =>
          <th key={label} scope="col">{label}</th>)}</tr></thead>
        <tbody>{query.data.items.map(row => <tr key={row.id}>
          <td>{manilaTimestamp.format(new Date(row.at))}</td><td>{row.actor}</td><td>{row.action.replace(/([a-z])([A-Z])/g, '$1 $2').replaceAll('.', ' · ')}</td>
          <td>{row.branch ?? 'Company-wide'}</td>
          <td>{row.documentType && row.documentId && grants.includes(permissions[row.documentType])
            ? <Link className="text-link" to={documentsRoot + '/' + row.documentType + '/' + row.documentId}>{row.documentNumber}</Link>
            : row.documentNumber ?? '—'}</td>
        </tr>)}</tbody>
      </Table> : <p>No events for this period.</p>}
      {(page > 1 || query.data.hasMore) && <div className="access-actions">
        <Button variant="light" disabled={page === 1} onClick={() => setPage(page - 1)}>Previous</Button>
        <span>Page {page}</span>
        <Button variant="light" disabled={!query.data.hasMore} onClick={() => setPage(page + 1)}>Next</Button>
      </div>}
    </>}
  </Card>
}
