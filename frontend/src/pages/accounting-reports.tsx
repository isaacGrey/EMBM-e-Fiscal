import { useState, type FormEvent } from 'react'
import { useQuery } from '@tanstack/react-query'
import { FileBarChart, Download, Printer } from 'lucide-react'
import { Link, useNavigate, useSearchParams } from 'react-router-dom'
import { Button, Card, ErrorState, Field, Input, LoadingState, Select, Table } from '@/components/ui'
import { api, apiBlob, errorMessage, manilaDate } from '@/lib/account-api'
import { documentPath, transactionNumber, type DocumentType } from '@/lib/document-api'
import { Reference } from './master-fields'
import { ReportBuilder } from './company-reports'
import './company-reports.css'

const reportChoices = [
  ['sales-register', 'Sales Register'], ['sales-summary', 'Sales Summary'], ['sales-customer', 'Sales by Customer'],
  ['sales-item', 'Sales by Item'], ['order-register', 'Sales Order Register'], ['memo-register', 'Credit Memo Register'],
  ['vat-summary', 'VAT Sales Summary'], ['discount-summary', 'Discount Summary'],
  ['activity-register', 'Sales and Credit Memo Detail'],
] as const
type Branch = { id: string; name: string }
type Drill = { kind: 'customer' | 'item' | 'month'; id: string | null; currency: string; month: string | null }
type ReportRow = { values: string[]; id?: string; type?: DocumentType; filter?: Drill }
type ReportPage = { title: string; page: number; hasMore: boolean; columns: { key: string; label: string; numeric: boolean }[]
  items: ReportRow[]; grandTotals: ReportRow[]; includesCreditMemos: boolean }
const date = (value: Date) => value.toISOString().slice(0, 10)
const isoDate = (value: string) => new Date(value + 'T00:00:00Z')

export function recentPeriod(months = 1) {
  const through = manilaDate()
  const from = isoDate(through)
  from.setUTCDate(1)
  from.setUTCMonth(from.getUTCMonth() - (months - 1))
  return { from: date(from), through }
}

export function PeriodFields({ prefix, initial, branch, branches }: {
  prefix: string; initial: { from: string; through: string }; branch?: string; branches: Branch[]
}) {
  return <>
    <Field id={prefix + '-from'} label="From date"><Input id={prefix + '-from'} name="from" type="date" defaultValue={initial.from} required /></Field>
    <Field id={prefix + '-through'} label="Through date"><Input id={prefix + '-through'} name="through" type="date" defaultValue={initial.through} required /></Field>
    <Field id={prefix + '-branch'} label="Branch"><Select id={prefix + '-branch'} name="branch" defaultValue={branch ?? ''}>
      <option value="">All branches</option>{branches.map(item => <option key={item.id} value={item.id}>{item.name}</option>)}
    </Select></Field>
  </>
}

export function AccountingReports({ base, branch, branches = [], grants, reconciliation, initialCustom }: {
  base: string; branch?: string; branches?: Branch[]; grants: string[]; reconciliation: boolean; initialCustom: boolean
}) {
  const navigate = useNavigate()
  const [incoming] = useSearchParams()
  const invoices = grants.includes('Invoice.View')
  const memos = grants.includes('CreditMemo.View')
  const available = reportChoices.filter(([key]) => key === 'order-register' ? grants.includes('SalesOrder.View')
    : key === 'memo-register' ? memos : key === 'sales-register' ? invoices : invoices || memos)
  const initialKind = available.find(([key]) => key === incoming.get('report'))?.[0]
  const requestedPeriod = { from: incoming.get('from') ?? '', through: incoming.get('through') ?? '' }
  const hasPeriod = !!initialKind && Object.values(requestedPeriod).every(value => /^\d{4}-\d{2}-\d{2}$/.test(value))
  const requestedBranch = branches.find(row => row.id === incoming.get('branch'))?.id
  const requestedCurrency = incoming.get('currency')?.match(/^[A-Z]{3}$/)?.[0]
  const [kind, setKind] = useState<string>(initialCustom ? 'custom' : initialKind ?? available[0]?.[0] ?? 'custom')
  const [customer, setCustomer] = useState('')
  const [item, setItem] = useState('')
  const [report, setReport] = useState(() => !initialCustom && hasPeriod && initialKind
    ? new URLSearchParams({ report: initialKind, ...requestedPeriod, ...(requestedBranch ? { branch: requestedBranch } : {}),
      ...(requestedCurrency ? { currency: requestedCurrency } : {}) }).toString() : '')
  const [drill, setDrill] = useState('')
  const [page, setPage] = useState(1)
  const [exportError, setExportError] = useState('')
  const request = drill || report
  const signedCredits = new URLSearchParams(request).get('report') === 'activity-register'
  const amount = (value: string) => {
    const formatted = transactionNumber(value)
    return signedCredits && formatted.startsWith('-') ? '(' + formatted.slice(1) + ')' : formatted
  }
  const endpoint = base + '/reports/accounting?'
  const results = useQuery({ queryKey: ['accounting-report', base, request, page], enabled: !!request, retry: false,
    queryFn: () => api<ReportPage>(endpoint + request + '&page=' + page) })

  function run(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const parameters = new URLSearchParams({ report: kind })
    const data = new FormData(event.currentTarget)
    for (const name of ['from', 'through', 'branch', 'currency']) {
      const value = String(data.get(name) ?? '').trim()
      if (value) parameters.set(name, name === 'currency' ? value.toUpperCase() : value)
    }
    if (customer) parameters.set('customer', customer)
    if (kind === 'sales-item' && item) parameters.set('item', item)
    if (parameters.toString() === request && page === 1) void results.refetch()
    setExportError(''); setPage(1); setDrill(''); setReport(parameters.toString())
  }

  function openDetail(filter: Drill) {
    const parameters = new URLSearchParams(report)
    parameters.set('report', 'activity-register')
    parameters.set('currency', filter.currency)
    if (filter.id) parameters.set(filter.kind, filter.id)
    if (filter.month) {
      const first = filter.month + '-01'
      const last = isoDate(first)
      last.setUTCMonth(last.getUTCMonth() + 1, 0)
      if (first > parameters.get('from')!) parameters.set('from', first)
      if (date(last) < parameters.get('through')!) parameters.set('through', date(last))
    }
    setExportError(''); setPage(1); setDrill(parameters.toString())
  }

  async function download(format: 'xlsx' | 'pdf') {
    setExportError('')
    try {
      const file = await apiBlob(endpoint + request + '&export=' + format, 'GET')
      const url = URL.createObjectURL(file)
      const link = document.createElement('a')
      link.href = url
      link.download = new URLSearchParams(request).get('report') + '.' + format
      link.click()
      setTimeout(() => URL.revokeObjectURL(url), 1000)
    } catch (error) { setExportError(errorMessage(error)) }
  }

  return <div className="workspace-stack accounting-reports">
    <Card className="workspace-card report-panel report-controls">
      <Field id="accounting-report-kind" label="Report"><Select id="accounting-report-kind" value={kind} onChange={event => {
        setKind(event.target.value); setReport(''); setDrill(''); setExportError(''); setPage(1)
      }}>
        {available.map(([key, label]) => <option key={key} value={key}>{label}</option>)}
        <option value="custom">Custom report</option>
        {reconciliation && grants.includes('Reconciliation.View') && <option value="reconciliation">Accounting Reconciliation</option>}
      </Select></Field>
      {kind === 'reconciliation' ? <div><Button asChild><Link to="/portal/client/reconciliation/reports"><FileBarChart size={16} /> Open reconciliation reports</Link></Button></div>
        : kind !== 'custom' && <form className="report-panel" onSubmit={run}>
          <div className="form-grid"><PeriodFields prefix="accounting-report" initial={hasPeriod ? requestedPeriod : recentPeriod()}
            branch={hasPeriod ? requestedBranch : branch} branches={branches} />
            {grants.includes('Customers.View') && <Reference id="accounting-report-customer" label="Customer" base={base + '/master-data'}
              kind="customers" emptyLabel="All customers" value={customer} onChange={setCustomer} />}
            {kind === 'sales-item' && grants.includes('Items.View') && <Reference id="accounting-report-item" label="Item" base={base + '/master-data'}
              kind="items" emptyLabel="All items" value={item} onChange={setItem} />}
            <Field id="accounting-report-currency" label="Currency code"><Input id="accounting-report-currency" name="currency"
              maxLength={3} pattern="[A-Za-z]{3}" placeholder="All currencies" defaultValue={requestedCurrency} /></Field>
          </div>
          <div><Button type="submit">Run report</Button></div>
        </form>}
    </Card>
    {kind === 'custom' && <ReportBuilder base={base} branch={branch} grants={grants} branches={branches} />}
    {request && <Card className="workspace-card report-panel report-print">
      {drill && <div className="report-controls"><Button variant="light" onClick={() => { setDrill(''); setPage(1) }}>Back to summary</Button></div>}
      {results.isPending ? <LoadingState label="Preparing report…" /> : results.isError ? <ErrorState>{errorMessage(results.error)}</ErrorState> : <>
        <h2>{results.data.title}</h2>
        <p>{new URLSearchParams(request).get('from')} to {new URLSearchParams(request).get('through')}</p>
        {grants.includes('Documents.Export') && <div className="access-actions report-controls">
          <Button variant="light" onClick={() => void download('xlsx')}><Download size={15} /> Excel</Button>
          <Button variant="light" onClick={() => void download('pdf')}><Download size={15} /> PDF</Button>
          <Button variant="light" onClick={() => window.print()}><Printer size={15} /> Print</Button>
        </div>}
        {exportError && <ErrorState>{exportError}</ErrorState>}
        {results.data.items.length ? <div className="table-scroll" role="region" aria-label={results.data.title + ' results'} tabIndex={0}>
          <Table className="workspace-table report-result-table">
            <thead><tr>{results.data.columns.map(column => <th key={column.key} scope="col" className={column.numeric ? 'report-number' : undefined}>{column.label}</th>)}</tr></thead>
            <tbody>{results.data.items.map((row, index) => {
              const target = row.id && row.type ? documentPath(row.type, row.id, true) : null
              const open = target ? () => navigate(target) : row.filter ? () => openDetail(row.filter!) : undefined
              return <tr key={row.id ?? index} className={open ? 'document-drilldown' : undefined} onDoubleClick={open}>
                {row.values.map((value, cell) => {
                  const column = results.data.columns[cell]
                  return <td key={column.key} className={column.numeric ? 'report-number' : undefined}>
                    {target && column.key === 'number' ? <Link className="text-link" to={target}>{value}</Link>
                      : row.filter && cell === 0 ? <button type="button" className="text-link" onClick={open}>{value}</button>
                        : column.numeric ? amount(value) : value}
                  </td>
                })}
              </tr>
            })}</tbody>
            <tfoot>{results.data.grandTotals.map((row, index) => <tr key={index}>{row.values.map((value, cell) => {
              const numeric = results.data.columns[cell].numeric
              return cell === 0 ? <th key={cell} scope="row">{value}</th> :
                <td key={cell} className={numeric ? 'report-number' : undefined}>{numeric ? amount(value) : value}</td>
            })}</tr>)}</tfoot>
          </Table>
        </div> : <p>No transactions match the selected filters.</p>}
        {(page > 1 || results.data.hasMore) && <div className="access-actions report-controls">
          <Button variant="light" disabled={page === 1} onClick={() => setPage(page - 1)}>Previous</Button>
          <span>Page {page}</span><Button variant="light" disabled={!results.data.hasMore} onClick={() => setPage(page + 1)}>Next</Button>
        </div>}
      </>}
    </Card>}
  </div>
}
