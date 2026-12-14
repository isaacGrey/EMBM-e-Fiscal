import { useState, type FormEvent } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link, useNavigate } from 'react-router-dom'
import { ActivityChart, chartDate } from '@/components/activity-chart'
import { Button, Card, ErrorState, Field, Input, LoadingState, Select, Table } from '@/components/ui'
import { api, errorMessage, manilaDate, manilaTimestamp } from '@/lib/account-api'
import { documentLabels, documentPath, documentTypes, statusName, type DocumentType } from '@/lib/document-api'
import { Reference } from './master-fields'
import './company-reports.css'

const root = '/portal/client'
const colors = ['#2458a5', '#166b61', '#8e5917']
const typePermissions = { SalesInvoice: 'Invoice.View', CreditMemo: 'CreditMemo.View', SalesOrder: 'SalesOrder.View' }
const fields = [
  ['date', 'Document date'], ['type', 'Document type'], ['number', 'Number'], ['customer', 'Customer'],
  ['branch', 'Branch'], ['currency', 'Currency'], ['gross', 'Gross sales'], ['discount', 'Discounts'], ['vat', 'VAT'],
  ['withholding', 'Withholding'], ['total', 'Total'], ['amountDue', 'Amount due'], ['credits', 'Credits used'],
] as const
const defaultFields = ['date', 'type', 'number', 'customer', 'currency', 'total', 'amountDue']

type Period = { from: string; through: string }
type Summary = { type: DocumentType; currency: string; count: number; total: number; vat: number; discount: number; withholding: number; amountDue: number }
type Dashboard = { types: DocumentType[]; totals: Summary[]; trend: { date: string; type: DocumentType; count: number }[]
  recent: { id: string; type: DocumentType; number: string; date: string; customerName: string; total: number; currency: string }[]
  activity: { id: number; at: string; actor: string; action: string }[] | null }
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
const actionName = (value: string) => value.replaceAll('.', ' · ').replace(/([a-z])([A-Z])/g, '$1 $2')

function DocLink({ id, type, children }: { id: string; type: DocumentType; children: string }) {
  return <Link className="text-link" to={documentPath(type, id, true)}>{children}</Link>
}

export function CompanyDashboard({ base, branch }: { base: string; branch?: string }) {
  const [period, setPeriod] = useState(dateRange)
  const params = new URLSearchParams({ ...period, ...(branch ? { branch } : {}) })
  const query = useQuery({ queryKey: ['company-dashboard', base, params.toString()],
    queryFn: () => api<Dashboard>(base + '/reports/dashboard?' + params), retry: false })
  function apply(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const data = filters(event.currentTarget)
    const next = { from: data.get('from')!, through: data.get('through')! }
    if (period.from === next.from && period.through === next.through) void query.refetch()
    else setPeriod(next)
  }
  const summary = query.data
  const trend = new Map<string, Record<string, number>>()
  summary?.trend.forEach(row => {
    const group = trend.get(row.date) ?? {}
    group[row.type] = row.count
    trend.set(row.date, group)
  })
  return <section className="workspace-stack" aria-label="Company dashboard">
    <Card className="workspace-card report-panel"><h2>Company dashboard</h2>
      <form className="connect-actions" onSubmit={apply}><Dates initial={period} /><Button type="submit">Apply dates</Button></form>
      {summary && <dl className="report-metrics">{summary.types.map(type => <div key={type}>
        <dt>{documentLabels[type]}s</dt><dd>{summary.totals.filter(row => row.type === type).reduce((sum, row) => sum + row.count, 0).toLocaleString('en-PH')}</dd>
      </div>)}</dl>}
    </Card>
    {query.isPending ? <LoadingState /> : query.isError ? <ErrorState>{errorMessage(query.error)}</ErrorState> : summary && <>
      {summary.types.length > 0 && <ActivityChart title="Posted documents by business date"
        data={[...trend.entries()].map(([date, values]) => ({ id: date, label: chartDate(date), ...values }))}
        series={summary.types.map(type => ({ key: type, label: documentLabels[type], color: colors[documentTypes.indexOf(type)] }))} />}
      {summary.totals.length > 0 && <Card className="workspace-card report-panel"><h2>Financial summary</h2>
        <div className="table-scroll" role="region" aria-label="Financial summary totals" tabIndex={0}><Table>
          <thead><tr>{['Document', 'Currency', 'Discounts', 'VAT', 'Withholding', 'Total', 'Amount due'].map(label => <th key={label} scope="col">{label}</th>)}</tr></thead>
          <tbody>{summary.totals.map(row => <tr key={row.type + row.currency}>
            <th scope="row">{documentLabels[row.type]}</th><td>{row.currency}</td>
            {[row.discount, row.vat, row.withholding, row.total, row.amountDue].map((value, index) => <td key={index}>{money(value, row.currency)}</td>)}
          </tr>)}</tbody>
        </Table></div><Link className="text-link" to={root + '/reports'}>Open transaction reports</Link>
      </Card>}
      <div className="report-pair">
        {summary.types.length > 0 && <Card className="workspace-card report-panel"><h2>Recently posted</h2>
          {summary.recent.length ? <ul className="report-feed">{summary.recent.map(row => <li key={row.id}>
            <div><DocLink id={row.id} type={row.type}>{row.number}</DocLink><small>{row.customerName} · {row.date}</small></div>
            <span>{money(row.total, row.currency)}</span>
          </li>)}</ul> : <p>No transactions in this period.</p>}
        </Card>}
        {summary.activity && <Card className="workspace-card report-panel"><h2>Recent activity</h2>
          {summary.activity.length ? <ul className="report-feed">{summary.activity.map(row => <li key={row.id}>
            <div>{actionName(row.action)}<small>{row.actor} · {manilaTimestamp.format(new Date(row.at))}</small></div>
          </li>)}</ul> : <p>No audit events in this period.</p>}
          <Link className="text-link" to={root + '/reports/audit'}>Open company audit trail</Link>
        </Card>}
      </div>
    </>}
  </section>
}

export function ReportBuilder({ base, branch, grants, branches = [] }: { base: string; branch?: string; grants: string[]
  branches?: { id: string; name: string }[] }) {
  const navigate = useNavigate()
  const types = documentTypes.filter(type => grants.includes(typePermissions[type]))
  const availableModes = reportModes.filter(item => !item.type || types.includes(item.type))
  const [mode, setMode] = useState<(typeof reportModes)[number]>(availableModes[0])
  const [layout, setLayout] = useState('detail')
  const [customer, setCustomer] = useState('')
  const [built, setBuilt] = useState('')
  const [page, setPage] = useState(1)
  const [error, setError] = useState('')
  const path = base + '/reports/builder?' + built + '&' + new URLSearchParams({ page: String(page) })
  const report = useQuery({ queryKey: ['report-builder', path], queryFn: () => api<ReportPage>(path), enabled: !!built, retry: false })
  function build(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = event.currentTarget
    const data = new FormData(form)
    const dataColumns = data.getAll('columns')
    setError('')
    if (layout === 'detail' && !dataColumns.length) { setError('Select at least one column.'); return }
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
        setMode(next); setLayout(next.layout); setBuilt(''); setPage(1)
      }}>
        {availableModes.map(item => <option key={item.id} value={item.id}>{item.label}</option>)}
      </Select></Field>
      {grants.includes('Reconciliation.View') && <Link className="text-link" to={root + '/reconciliation'}>Accounting Reconciliation Reports</Link>}
      <form className="report-panel" onSubmit={build} key={mode.id}>
        <div className="form-grid"><Dates initial={dateRange()} />
          <Field id="report-type" label="Transaction type"><Select id="report-type" name="type" defaultValue={mode.type}><option value="">All permitted types</option>
            {types.map(type => <option key={type} value={type}>{documentLabels[type]}</option>)}
          </Select></Field>
          {grants.includes('Customers.View') && <Reference id="report-customer" label="Customer" base={base + '/master-data'} kind="customers"
            searchable value={customer} onChange={setCustomer} emptyLabel="All customers" />}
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
