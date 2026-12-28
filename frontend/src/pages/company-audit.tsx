import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link, useNavigate, useSearchParams } from 'react-router-dom'
import { Download } from 'lucide-react'
import { Button, Card, Dialog, DialogContent, ErrorState, Field, Input, LoadingState, Select, Table } from '@/components/ui'
import { api, apiBlob, errorMessage, manilaDate } from '@/lib/account-api'
import { documentPath, type DocumentType } from '@/lib/document-api'

type AuditRow = { id: number; at: string; actor: string; actorId: string | null; action: string; branch: string | null;
  documentId: string | null; documentNumber: string | null; documentType: DocumentType | null
  endpoint: string | null; method: string | null; statusCode: number | null; company: string; module: string
  description: string; recordType: string | null; record: string | null; result: string
  changes: { field: string; previous: string | null; current: string | null }[] }
type AuditPage = { hasMore: boolean; items: AuditRow[] }
const actionLabel = (action: string) => action.replace(/([a-z])([A-Z])/g, '$1 $2').replaceAll('.', ' · ')
const auditTime = new Intl.DateTimeFormat('en-PH', { dateStyle: 'medium', timeStyle: 'medium', timeZone: 'Asia/Manila' })

export function CompanyAudit({ base, grants }: { base: string; grants: string[] }) {
  const navigate = useNavigate()
  const [params] = useSearchParams()
  const branch = params.get('branch')?.match(/^[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}$/i)?.[0]
  const [period, setPeriod] = useState(() => ({
    from: params.get('from')?.match(/^\d{4}-\d{2}-\d{2}$/)?.[0] ?? manilaDate(),
    through: params.get('through')?.match(/^\d{4}-\d{2}-\d{2}$/)?.[0] ?? manilaDate(),
  }))
  const [activity, setActivity] = useState('')
  const [search, setSearch] = useState('')
  const [selected, setSelected] = useState<AuditRow>()
  const [page, setPage] = useState(1)
  const [exporting, setExporting] = useState(false)
  const [exportError, setExportError] = useState('')
  const path = base + '/reports/audit?' + new URLSearchParams({ ...period, page: String(page),
    ...(activity ? { activity } : {}), ...(search ? { q: search } : {}), ...(branch ? { branch } : {}) })
  const query = useQuery({ queryKey: ['company-audit', path], queryFn: () => api<AuditPage>(path), retry: false })
  const permissions = { SalesOrder: 'SalesOrder.View', SalesInvoice: 'Invoice.View', CreditMemo: 'CreditMemo.View' }
  async function exportAudit() {
    setExporting(true)
    setExportError('')
    try {
      const file = await apiBlob(path + '&export=true&all=true', 'GET')
      const url = URL.createObjectURL(file)
      const link = document.createElement('a')
      link.href = url
      link.download = 'efiscal-company-audit.xlsx'
      link.click()
      setTimeout(() => URL.revokeObjectURL(url), 1000)
    } catch (error) { setExportError(errorMessage(error)) }
    finally { setExporting(false) }
  }
  return <Card className="workspace-card workspace-stack">
    <h2>Company audit trail</h2>
    <div className="form-grid">
      <Field id="audit-from" label="From date"><Input id="audit-from" type="date" value={period.from}
        onChange={event => { setPeriod({ ...period, from: event.target.value }); setPage(1) }} /></Field>
      <Field id="audit-through" label="Through date"><Input id="audit-through" type="date" value={period.through}
        onChange={event => { setPeriod({ ...period, through: event.target.value }); setPage(1) }} /></Field>
      <Field id="audit-activity" label="Activity"><Select id="audit-activity" value={activity}
        onChange={event => { setActivity(event.target.value); setPage(1) }}>
        <option value="">All activity</option><option value="session">Sign-ins and sign-outs</option>
        <option value="navigation">Tab visits</option>
        <option value="access">Record access</option><option value="action">Changes and actions</option>
      </Select></Field>
    </div>
    <form className="connect-actions" onSubmit={event => {
      event.preventDefault()
      setSearch(String(new FormData(event.currentTarget).get('q') ?? '').trim())
      setPage(1)
    }}>
      <Field id="audit-search" label="Search by user, action or transaction number">
        <Input id="audit-search" name="q" type="search" maxLength={120} />
      </Field>
      <Button type="submit">Search</Button>
    </form>
    {query.isPending ? <LoadingState /> : query.isError ? <ErrorState>{errorMessage(query.error)}</ErrorState> : <>
      {grants.includes('Documents.Export') && <div><Button type="button" variant="light" disabled={exporting}
        onClick={() => void exportAudit()}><Download size={16} aria-hidden="true" />{exporting ? 'Exporting…' : 'Export filtered audit to Excel'}</Button></div>}
      {exportError && <ErrorState>{exportError}</ErrorState>}
      {query.data.items.length ? <div className="doc-table" role="region" aria-label="Audit events" tabIndex={0}><Table aria-label="Company audit trail">
        <thead><tr>{['Time · Manila', 'User', 'Action', 'Module', 'Record', 'Company / Branch', 'Result', 'Details'].map(label =>
          <th key={label} scope="col">{label}</th>)}</tr></thead>
        <tbody>{query.data.items.map(row => {
          const document = row.documentType && row.documentId && grants.includes(permissions[row.documentType])
            ? documentPath(row.documentType, row.documentId, true) : null
          return <tr key={row.id} className={document ? 'document-drilldown' : undefined} onDoubleClick={document ? event => {
            if (!(event.target instanceof Element) || !event.target.closest('a,button')) navigate(document)
          } : undefined}>
            <td>{auditTime.format(new Date(row.at))}</td><td>{row.actor}</td><td>{row.description ?? actionLabel(row.action)}
              {row.method === 'NAVIGATE' && <small className="audit-tab-path">{row.endpoint?.replace('/portal/client/', '')}</small>}
            </td>
            <td>{row.module}</td>
            <td>{document ? <Link className="text-link" to={document}>{row.documentNumber}</Link> : row.record ?? '—'}
              {row.recordType && <small className="audit-tab-path">{row.recordType}</small>}</td>
            <td>{row.company}<small className="audit-tab-path">{row.branch ?? 'Company-wide'}</small></td>
            <td>{row.result}</td>
            <td><Button type="button" variant="light" onClick={() => setSelected(row)}>
              {row.changes?.length ? 'View changes (' + row.changes.length + ')' : 'View details'}
            </Button></td>
          </tr>
        })}</tbody>
      </Table></div> : <p>No events for this period.</p>}
      {(page > 1 || query.data.hasMore) && <div className="access-actions">
        <Button variant="light" disabled={page === 1} onClick={() => setPage(page - 1)}>Previous</Button>
        <span>Page {page}</span>
        <Button variant="light" disabled={!query.data.hasMore} onClick={() => setPage(page + 1)}>Next</Button>
      </div>}
    </>}
    <Dialog open={!!selected} onOpenChange={open => { if (!open) setSelected(undefined) }}>
      {selected && <DialogContent title="Audit event details" description={selected.description ?? actionLabel(selected.action)}>
        <dl className="workspace-definitions">
          <div><dt>User</dt><dd>{selected.actor}</dd></div>
          {selected.actorId && <div><dt>User ID</dt><dd>{selected.actorId}</dd></div>}
          <div><dt>Time · Manila</dt><dd>{auditTime.format(new Date(selected.at))}</dd></div>
          <div><dt>Company</dt><dd>{selected.company}</dd></div>
          <div><dt>Module</dt><dd>{selected.module}</dd></div>
          <div><dt>Branch</dt><dd>{selected.branch ?? 'Company-wide'}</dd></div>
          <div><dt>Result</dt><dd>{selected.result}{selected.statusCode ? ' · HTTP ' + selected.statusCode : ''}</dd></div>
          {selected.record && <div><dt>{selected.recordType || 'Record'}</dt><dd>{selected.record}</dd></div>}
        </dl>
        {(selected.action === 'PasswordChanged' || selected.action === 'PasswordReset') &&
          <p>This event records the password update. Password values are never recorded in the audit trail.</p>}
        {selected.changes?.length > 0 && <div className="table-scroll" role="region" aria-label="Changed fields" tabIndex={0}>
          <Table className="workspace-table"><thead><tr><th>Field</th><th>Previous value</th><th>New value</th></tr></thead>
            <tbody>{selected.changes.map(change => <tr key={change.field}><th scope="row">{change.field}</th>
              <td>{change.previous ?? '—'}</td><td>{change.current ?? '—'}</td></tr>)}</tbody>
          </Table>
        </div>}
      </DialogContent>}
    </Dialog>
  </Card>
}
