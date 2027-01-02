import { useState } from 'react'
import { Badge, Button, Dialog, DialogContent, ErrorState, Field, Input, LoadingState, Select, Table } from '@/components/ui'
import { transactionNumber, type DocumentSourceChoice } from '@/lib/document-api'

export function DocumentSourcePicker({ credit, rows, search, setSearch, loading, error, select, close }: {
  credit: boolean; rows: DocumentSourceChoice[]; search: string; setSearch: (value: string) => void
  loading: boolean; error?: string; select: (row: DocumentSourceChoice) => void; close: () => void
}) {
  const [status, setStatus] = useState('')
  const [origin, setOrigin] = useState('')
  const statuses = credit ? ['Posted', 'Partially credited'] : ['Open', 'Partially invoiced']
  const title = credit ? 'Select a Sales Invoice' : 'Select a Sales Order'
  const matches = rows.filter(row => (!status || row.status === status) && (!origin || (row.kind === 'Native') === (origin === 'native')))
  const amount = (row: DocumentSourceChoice, value?: string | null) => value == null ? '—' : row.currency + ' ' + transactionNumber(value)
  return <Dialog open onOpenChange={open => { if (!open) close() }}>
    <DialogContent className="doc-source-picker" title={title} description="Choose a document to load the lines still available.">
      <div className="doc-source-picker-filters">
        <Field id="source-picker-search" label="Search number or reference">
          <Input id="source-picker-search" type="search" value={search} maxLength={120} onChange={event => setSearch(event.target.value)} />
        </Field>
        <Field id="source-picker-status" label="Status"><Select id="source-picker-status" value={status} onChange={event => setStatus(event.target.value)}>
          <option value="">All eligible statuses</option>
          {[...new Set([...statuses, ...rows.map(row => row.status)])].map(value => <option key={value}>{value}</option>)}
        </Select></Field>
        <Field id="source-picker-origin" label="Source"><Select id="source-picker-origin" value={origin} onChange={event => setOrigin(event.target.value)}>
          <option value="">All sources</option><option value="native">eFiscal</option><option value="external">Connected accounting</option>
        </Select></Field>
      </div>
      {error ? <ErrorState>{error}</ErrorState> : loading ? <LoadingState label="Checking available sources…" /> : matches.length ? (
        <>
          <div className="doc-table doc-source-picker-results" role="region" aria-label={credit ? 'Eligible Sales Invoices' : 'Available Sales Orders'} tabIndex={0}>
            <Table>
              <thead><tr>
                <th scope="col">{credit ? 'Invoice No.' : 'Order No.'}</th><th scope="col">Date</th><th scope="col">Reference</th>
                <th scope="col">{credit ? 'Invoice Amount' : 'Total Amount'}</th>
                {credit && <th scope="col">Previous Credits</th>}
                <th scope="col">{credit ? 'Remaining Creditable Amount' : 'Remaining Amount'}</th><th scope="col">Status</th>
              </tr></thead>
              <tbody>{matches.map(row =>
                <tr key={row.kind + row.id} onDoubleClick={() => select(row)}>
                  <td><button type="button" className="text-link" onClick={() => select(row)}>{row.number}</button>
                    {row.provider && <small className="doc-source-provider">{row.provider}</small>}</td>
                  <td>{row.date}</td><td>{row.reference ?? '—'}</td><td>{amount(row, row.total)}</td>
                  {credit && <td>{amount(row, row.usedAmount)}</td>}
                  <td>{amount(row, row.remainingAmount)}</td><td><Badge>{row.status}</Badge></td>
                </tr>)}</tbody>
            </Table>
          </div>
          <ul className="doc-source-picker-cards" aria-label={credit ? 'Eligible Sales Invoices' : 'Available Sales Orders'}>
            {matches.map(row => <li key={row.kind + row.id}><button type="button" onClick={() => select(row)}>
              <span><strong>{row.number}</strong><small>{row.date}{row.provider && ' · ' + row.provider}</small>
                {row.reference && <small>{row.reference}</small>}</span>
              <span><strong>{amount(row, row.remainingAmount)}</strong><small>Remaining</small><small>{row.status}</small></span>
            </button></li>)}
          </ul>
        </>
      ) : <p role="status">No eligible documents match these filters.</p>}
      <div className="doc-actions"><Button type="button" variant="light" onClick={close}>{credit ? 'Close' : 'Continue without changing source'}</Button></div>
    </DialogContent>
  </Dialog>
}
