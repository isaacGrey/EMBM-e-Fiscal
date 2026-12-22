import { useState, type FormEvent } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link, useNavigate } from 'react-router-dom'
import { Button, Card, ErrorState, Field, Input, LoadingState, Select, Table } from '@/components/ui'
import { api, errorMessage, manilaDate } from '@/lib/account-api'
import { documentLabels, documentPath, documentTypes, statusName, type DocumentType } from '@/lib/document-api'
import { Reference } from './master-fields'
import './company-reports.css'

const root = '/portal/client'
const typePermissions = { SalesInvoice: 'Invoice.View', CreditMemo: 'CreditMemo.View', SalesOrder: 'SalesOrder.View' }
const fields = [
  ['date', 'Document date'], ['type', 'Document type'], ['number', 'Number'], ['customer', 'Customer'],
  ['branch', 'Branch'], ['currency', 'Currency'], ['gross', 'Gross sales'], ['discount', 'Discounts'], ['vat', 'VAT'],
  ['withholding', 'Withholding'], ['total', 'Total'], ['amountDue', 'Amount due'], ['credits', 'Credits used'],
] as const
const defaultFields = ['date', 'type', 'number', 'customer', 'currency', 'total', 'amountDue']

type Period = { from: string; through: string }
type ReportPage = { page: number; hasMore: boolean; columns: { key: string; label: string; numeric: boolean }[]
  items: { values: string[]; id?: string; type?: DocumentType }[]
  totals: { currency: string; count: number; credits: number; discount: number; vat: number; withholding: number; total: number; amountDue: number }[] }
const reportModes = [
  { id: 'invoices', label: 'Sales Reports', type: 'SalesInvoice', layout: 'detail' },
  { id: 'orders', label: 'Sales Order Reports', type: 'SalesOrder', layout: 'detail' },
  { id: 'memos', label: 'Credit Memo Reports', type: 'CreditMemo', layout: 'detail' },
  { id: 'customers', label: 'Customer Reports', type: '', layout: 'summary', group: 'customer' },
  { id: 'tax', label: 'Tax and Discount Reports', type: 'SalesInvoice', layout: 'summary', group: 'month' },
  { id: 'credits', label: 'Credit Usage Reports', type: '', layout: 'summary', group: 'month' },
  { id: 'custom', label: 'Custom Report', type: '', layout: 'detail' },
] as const

function dateRange() {
  const through = manilaDate()
  const from = new Date(through + 'T00:00:00Z')
  from.setUTCDate(from.getUTCDate() - 29)
  return { from: from.toISOString().slice(0, 10), through }
}

function Dates({ initial }: { initial: Period }) {
  return <>
    <Field id="report-from" label="From date"><Input type="date" name="from" id="report-from" defaultValue={initial.from} required /></Field>
    <Field id="report-through" label="Through date"><Input type="date" name="through" id="report-through" defaultValue={initial.through} required /></Field>
  </>
}

const filters = (form: HTMLFormElement, branch?: string) => {
  const data = new FormData(form)
  return new URLSearchParams({ from: String(data.get('from')), through: String(data.get('through')), ...(branch ? { branch } : {}) })
}
const money = (value: number, currency: string) => new Intl.NumberFormat('en-PH', { style: 'currency', currency }).format(value)
const reportAmount = new Intl.NumberFormat('en-PH', { minimumFractionDigits: 2, maximumFractionDigits: 2 })
function DocLink({ id, type, children }: { id: string; type: DocumentType; children: string }) {
  return <Link className="text-link" to={documentPath(type, id, true)}>{children}</Link>
}

export function ReportBuilder({ base, branch, grants, branches = [] }: { base: string; branch?: string; grants: string[]
  branches?: { id: string; name: string }[] }) {
  const navigate = useNavigate()
  const types = documentTypes.filter(type => grants.includes(typePermissions[type]))
  const availableModes = reportModes.filter(item => !item.type || types.includes(item.type))
  const [mode, setMode] = useState<(typeof reportModes)[number]>(availableModes[0])
  const [reportType, setReportType] = useState<string>(availableModes[0].type)
  const [layout, setLayout] = useState('detail')
  const [customer, setCustomer] = useState('')
  const [built, setBuilt] = useState('')
  const [page, setPage] = useState(1)
  const [error, setError] = useState('')
  const path = base + '/reports/builder?' + built + '&' + new URLSearchParams({ page: String(page) })
  const report = useQuery({ queryKey: ['report-builder', path], queryFn: () => api<ReportPage>(path), enabled: !!built, retry: false })
  const reportFields = useQuery({ queryKey: ['report-builder-fields', base], enabled: layout === 'detail',
    queryFn: () => api<{ key: string; label: string }[]>(base + '/reports/builder/columns'), retry: false })
  const typeScope = ({ SalesOrder: 'sales-order', SalesInvoice: 'sales-invoice', CreditMemo: 'credit-memo' } as Record<string, string>)[reportType]
  const customFields = reportFields.data?.filter(({ key }) => {
    const kind = key.split('.')[1]
    return !typeScope || kind === 'customers' || kind === 'items' || kind === typeScope || kind.startsWith(typeScope + '-')
  }) ?? []
  function build(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = event.currentTarget
    const data = new FormData(form)
    const dataColumns = data.getAll('columns')
    setError('')
    if (layout === 'detail' && (!dataColumns.length || dataColumns.length > 40)) { setError('Select one to 40 columns.'); return }
    const params = filters(form)
    for (const name of ['type', 'layout', 'groupBy', 'branch', 'delivery']) {
      const value = data.get(name)
      if (value) params.set(name, String(value))
    }
    if (dataColumns.length) params.set('columns', dataColumns.join(','))
    if (customer) params.set('customer', customer)
    if (built === params.toString() && page === 1) void report.refetch()
    setPage(1)
    setBuilt(params.toString())
  }
  return <div className="workspace-stack">
    <Card className="workspace-card report-panel report-controls"><h2>Report workspace</h2>
      <Field id="report-category" label="Report"><Select id="report-category" value={mode.id} onChange={event => {
        const next = reportModes.find(item => item.id === event.target.value)!
        setMode(next); setReportType(next.type); setLayout(next.layout); setBuilt(''); setPage(1)
      }}>
        {availableModes.map(item => <option key={item.id} value={item.id}>{item.label}</option>)}
      </Select></Field>
      {grants.includes('Reconciliation.View') && <Link className="text-link" to={root + '/reconciliation'}>Accounting Reconciliation Reports</Link>}
      <form className="report-panel" onSubmit={build} key={mode.id}>
        <div className="form-grid"><Dates initial={dateRange()} />
          <Field id="report-type" label="Transaction type"><Select id="report-type" name="type" value={reportType}
            onChange={event => setReportType(event.target.value)}><option value="">All permitted types</option>
            {types.map(type => <option key={type} value={type}>{documentLabels[type]}</option>)}
          </Select></Field>
          {grants.includes('Customers.View') && <Reference id="report-customer" label="Customer" base={base + '/master-data'} kind="customers"
            value={customer} onChange={setCustomer} emptyLabel="All customers" />}
          <Field id="report-branch" label="Branch"><Select id="report-branch" name="branch" defaultValue={branch ?? ''}>
            <option value="">All branches</option>{branches.map(item => <option key={item.id} value={item.id}>{item.name}</option>)}
          </Select></Field>
          <Field id="report-status" label="Email delivery status"><Select id="report-status" name="delivery">
            <option value="">All statuses</option>
            {['PendingPdf', 'Queued', 'Sending', 'AcceptedByProvider', 'Delivered', 'RetryScheduled', 'RequiresReview', 'Failed', 'Bounced']
              .map(value => <option key={value} value={value}>{value === 'PendingPdf' ? 'Pending PDF' : statusName(value)}</option>)}
          </Select></Field>
          <Field id="report-layout" label="Report layout"><Select id="report-layout" name="layout" value={layout} onChange={event => setLayout(event.target.value)}>
            <option value="detail">Detailed transactions</option><option value="summary">Summary totals</option>
          </Select></Field>
          {layout === 'summary' && <Field id="report-grouping" label="Group by"><Select id="report-grouping" name="groupBy" defaultValue={'group' in mode ? mode.group : 'type'}>
            <option value="type">Transaction type</option><option value="date">Day</option><option value="month">Month</option>
            <option value="customer">Customer</option><option value="branch">Branch</option>
          </Select></Field>}
        </div>
        {layout === 'detail' && <fieldset className="report-columns"><legend>Columns</legend>{fields.map(([key, title]) => <label key={key}>
          <input type="checkbox" name="columns" value={key} defaultChecked={defaultFields.includes(key)} /> {title}
        </label>)}</fieldset>}
        {layout === 'detail' && customFields.length > 0 && <fieldset className="report-columns"><legend>Custom fields</legend>
          {customFields.map(field => <label key={field.key}><input type="checkbox" name="columns" value={field.key} /> {field.label}</label>)}
        </fieldset>}
        {error && <ErrorState>{error}</ErrorState>}
        <div><Button type="submit">{built ? 'Refresh report' : 'Generate report'}</Button></div>
      </form>
    </Card>
    {built && <Card className="workspace-card report-panel report-print"><h2>{mode.label}</h2>
      <p>{new URLSearchParams(built).get('from')} to {new URLSearchParams(built).get('through')}</p>
      {report.isPending ? <LoadingState /> : report.isError ? <ErrorState>{errorMessage(report.error)}</ErrorState> : <>
        {grants.includes('Documents.Export') && <div className="access-actions report-controls"><Button asChild variant="light">
          <a href={'/api' + path + '&export=true'} download>Export custom report to Excel</a>
        </Button><Button variant="light" type="button" onClick={() => window.print()}>Print / Save as PDF</Button></div>}
        {report.data.items.length ? <div className="table-scroll" role="region" aria-label="Custom report results" tabIndex={0}><Table className="workspace-table report-result-table">
          <thead><tr>{report.data.columns.map(column => <th key={column.key} scope="col" className={column.numeric ? 'report-number' : undefined}>{column.label}</th>)}
            {report.data.items[0].id && !report.data.columns.some(x => x.key === 'number') && <th scope="col">Record</th>}
          </tr></thead>
          <tbody>{report.data.items.map((row, index) => {
            const document = row.id && row.type ? documentPath(row.type, row.id, true) : null
            return <tr key={row.id ?? index} className={document ? 'document-drilldown' : undefined} onDoubleClick={document ? () => navigate(document) : undefined}>
            {row.values.map((value, cell) => {
              const column = report.data.columns[cell]
              const display = column.numeric && column.key !== 'count' && column.key !== 'credits' ? reportAmount.format(Number(value)) : value
              return <td key={cell} className={column.numeric ? 'report-number' : undefined}>
                {row.id && row.type && column.key === 'number' ? <DocLink id={row.id} type={row.type}>{value}</DocLink> : display}
              </td>
            })}
            {row.id && row.type && !report.data.columns.some(column => column.key === 'number') &&
              <td><DocLink id={row.id} type={row.type}>Open document</DocLink></td>}
            </tr>
          })}</tbody>
        </Table></div> : <p>No transactions match this report.</p>}
        {report.data.totals.length > 0 && <><h3>Grand totals by currency</h3><div className="table-scroll" role="region" aria-label="Grand totals" tabIndex={0}><Table className="workspace-table" aria-label="Report totals">
          <thead><tr><th>Currency</th><th className="report-number">Documents</th><th className="report-number">Credits used</th>
            <th className="report-number">Discounts</th><th className="report-number">VAT</th><th className="report-number">Withholding</th>
            <th className="report-number">Total</th><th className="report-number">Amount due</th></tr></thead>
          <tbody>{report.data.totals.map(row => <tr key={row.currency}><th scope="row">{row.currency}</th>
            <td className="report-number">{row.count}</td><td className="report-number">{row.credits}</td>
            {[row.discount, row.vat, row.withholding, row.total, row.amountDue].map((amount, index) =>
              <td className="report-number" key={index}>{money(amount, row.currency)}</td>)}
          </tr>)}</tbody>
        </Table></div></>}
        {(page > 1 || report.data.hasMore) && <div className="access-actions">
          <Button variant="light" disabled={page === 1} onClick={() => setPage(page - 1)}>Previous</Button>
          <span>Page {page}</span><Button variant="light" disabled={!report.data.hasMore} onClick={() => setPage(page + 1)}>Next</Button>
        </div>}
      </>}
    </Card>}
  </div>
}
