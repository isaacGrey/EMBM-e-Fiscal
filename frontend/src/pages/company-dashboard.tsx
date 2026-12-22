import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { ActivityChart } from '@/components/activity-chart'
import { Button, Card, ErrorState, Field, Input, LoadingState, Select, Table } from '@/components/ui'
import { api, errorMessage, manilaDate } from '@/lib/account-api'
import { documentLabels, documentPath, type DocumentType } from '@/lib/document-api'
import { recentPeriod } from './accounting-reports'

type CurrencyTotal<Key> = { key: Key; label: string; grossSales: number; discount: number; credits: number; netSales: number
  vat: number; vatable: number; exempt: number; zeroRated: number; nonVat: number; quantity: number }
type Dashboard = {
  credits: number; types: DocumentType[]; revenue: CurrencyTotal<string>[]
  monthly: CurrencyTotal<{ currency: string; month: number }>[]
  monthlyInvoices: { currency: string; month: number; netSales: number }[]
  customers: CurrencyTotal<{ currency: string; referenceId: string }>[]
  items: CurrencyTotal<{ currency: string; referenceId: string }>[]
  totals: { type: DocumentType; currency: string; count: number; total: number }[]
  recent: { id: string; type: DocumentType; date: string; number: string; customerName: string; total: number; currency: string }[]
}
const money = (value: number, currency: string) => new Intl.NumberFormat('en-PH', {
  style: 'currency', currency, minimumFractionDigits: 2, maximumFractionDigits: 2
}).format(value)
const monthName = new Intl.DateTimeFormat('en-PH', { month: 'short', year: 'numeric', timeZone: 'UTC' })
const types = ['SalesOrder', 'SalesInvoice', 'CreditMemo'] as const
const transactionReports = { SalesOrder: 'order-register', SalesInvoice: 'sales-register', CreditMemo: 'memo-register' }

const chartChoices = [['net', 'Net sales after credit memos'], ['invoices', 'Invoiced sales excluding VAT'], ['volume', 'Posted transaction counts']] as const
type ChartKey = typeof chartChoices[number][0]

function selectedCharts(key: string): ChartKey[] {
  try {
    const values: unknown = JSON.parse(localStorage.getItem(key) ?? 'null')
    if (Array.isArray(values)) return chartChoices.map(([kind]) => kind).filter(kind => values.includes(kind))
  } catch { /* Browser storage is optional. */ }
  return ['net']
}

function quarterPeriods() {
  const today = manilaDate()
  const current = new Date(today + 'T00:00:00Z')
  const firstMonth = Math.floor(current.getUTCMonth() / 3) * 3
  return Array.from({ length: 8 }, (_, index) => {
    const start = new Date(Date.UTC(current.getUTCFullYear(), firstMonth - index * 3, 1))
    const end = new Date(Date.UTC(start.getUTCFullYear(), start.getUTCMonth() + 3, 0))
    return { label: `Q${start.getUTCMonth() / 3 + 1} ${start.getUTCFullYear()}`,
      from: start.toISOString().slice(0, 10), through: index === 0 ? today : end.toISOString().slice(0, 10) }
  })
}

export function CompanyDashboard({ base, branch, branches, userId, canReport }: { base: string; branch?: string
  branches: { id: string; name: string }[]; userId: string; canReport: boolean }) {
  const initial = recentPeriod(6)
  const [filters, setFilters] = useState({ ...initial, branch: branch ?? '' })
  const [draft, setDraft] = useState(initial)
  const [period, setPeriod] = useState('')
  const quarters = quarterPeriods()
  const preferenceKey = 'efiscal-dashboard-charts:' + userId + ':' + base
  const [charts, setCharts] = useState(() => selectedCharts(preferenceKey))
  function toggleChart(kind: ChartKey, enabled: boolean) {
    const next = enabled ? [...charts, kind] : charts.filter(value => value !== kind)
    setCharts(next)
    try { localStorage.setItem(preferenceKey, JSON.stringify(next)) } catch { /* Keep the selection for this visit. */ }
  }
  const [selectedCurrency, setCurrency] = useState('')
  const params = new URLSearchParams(filters)
  if (!filters.branch) params.delete('branch')
  if (selectedCurrency) params.set('currency', selectedCurrency)
  const query = useQuery({ queryKey: ['company-dashboard', base, params.toString()], retry: false,
    queryFn: () => api<Dashboard>(base + '/reports/dashboard?' + params) })
  const data = query.data
  const currencies = [...new Set([...data?.revenue.map(row => row.key) ?? [], ...data?.totals.map(row => row.currency) ?? []])]
  const currency = currencies.includes(selectedCurrency) ? selectedCurrency : data?.revenue[0]?.key ?? currencies[0]
  const sales = data?.revenue.find(row => row.key === currency)
  const monthValues = new Map(data?.monthly.filter(row => row.key.currency === currency).map(row => [row.key.month, row.netSales]))
  const invoiceValues = new Map(data?.monthlyInvoices?.filter(row => row.currency === currency).map(row => [row.month, row.netSales]))
  const dates = []
  if (sales) {
    const month = new Date(filters.from.slice(0, 7) + '-01T00:00:00Z')
    const last = new Date(filters.through + 'T00:00:00Z')
    while (month <= last) {
      const key = month.getUTCFullYear() * 100 + month.getUTCMonth() + 1
      dates.push({ label: monthName.format(month), netSales: monthValues.get(key) ?? 0, invoices: invoiceValues.get(key) ?? 0 })
      month.setUTCMonth(month.getUTCMonth() + 1)
    }
  }
  function reportLink(report: string) {
    const filter = new URLSearchParams({ ...filters, report })
    if (currency) filter.set('currency', currency)
    return '/portal/client/reports?' + filter
  }
  return <section className="workspace-stack" aria-label="Company dashboard">
    <Card className="workspace-card report-panel">
      <form className="form-grid dashboard-filters" onSubmit={event => {
        event.preventDefault()
        const form = new FormData(event.currentTarget)
        const next = { from: String(form.get('from')), through: String(form.get('through')), branch: String(form.get('branch') ?? '') }
        if (next.from === filters.from && next.through === filters.through && next.branch === filters.branch) void query.refetch()
        else setFilters(next)
      }}>
        <Field id="dashboard-period" label="Period"><Select id="dashboard-period" value={period} onChange={event => {
          setPeriod(event.target.value)
          const quarter = quarters.find(value => value.from === event.target.value)
          if (quarter) setDraft({ from: quarter.from, through: quarter.through })
        }}><option value="">Custom dates</option>
          {quarters.map(quarter => <option key={quarter.from} value={quarter.from}>{quarter.label}</option>)}
        </Select></Field>
        <Field id="dashboard-from" label="From date"><Input id="dashboard-from" name="from" type="date" required value={draft.from}
          onChange={event => { setPeriod(''); setDraft({ ...draft, from: event.target.value }) }} /></Field>
        <Field id="dashboard-through" label="Through date"><Input id="dashboard-through" name="through" type="date" required value={draft.through}
          onChange={event => { setPeriod(''); setDraft({ ...draft, through: event.target.value }) }} /></Field>
        <Field id="dashboard-branch" label="Branch"><Select id="dashboard-branch" name="branch" defaultValue={branch ?? ''}>
          <option value="">All branches</option>{branches.map(row => <option key={row.id} value={row.id}>{row.name}</option>)}
        </Select></Field>
        <div className="report-filter-button"><Button type="submit">Apply filters</Button></div>
      </form>
      <details><summary>Choose dashboard charts</summary>
        <fieldset className="report-columns"><legend>Visible charts</legend>
          {chartChoices.map(([key, label]) => <label key={key}><input type="checkbox" checked={charts.includes(key)}
            onChange={event => toggleChart(key, event.target.checked)} /> {label}</label>)}
        </fieldset>
      </details>
    </Card>
    {query.isPending ? <LoadingState label="Loading sales activity…" /> : query.isError ? <ErrorState>{errorMessage(query.error)}</ErrorState> : data && <>
      <Card className="workspace-card report-panel">
        {currencies.length > 1 && <Field id="dashboard-currency" label="Reporting currency"><Select id="dashboard-currency" value={currency}
          onChange={event => setCurrency(event.target.value)}>{currencies.map(code => <option key={code}>{code}</option>)}</Select></Field>}
        <dl className="report-metrics">
          {sales && <>
            <div><dt>Gross invoiced sales excluding VAT</dt><dd>{money(sales.grossSales, currency)}</dd></div>
            <div><dt>Net sales after discounts and credit memos</dt><dd>{money(sales.netSales, currency)}</dd></div>
          </>}
          <div><dt>Remaining Save &amp; Send Credits</dt><dd>{data.credits.toLocaleString('en-PH')}</dd></div>
        </dl>
        {sales && <p>Based on posted invoices and credit memos visible to your role.</p>}
      </Card>
      {charts.length > 0 && <div className="report-pair">
        {charts.includes('net') && <ActivityChart title={'Monthly net sales' + (currency ? ' · ' + currency : '')} data={dates}
          series={[{ key: 'netSales', label: 'Net sales', color: '#245878' }]} formatValue={currency ? value => money(value, currency) : undefined}
          reportLink={canReport && data.types.some(type => type !== 'SalesOrder') ? reportLink('activity-register') : undefined} />}
        {charts.includes('invoices') && data.types.includes('SalesInvoice') && <ActivityChart
          title={'Monthly invoiced sales excluding VAT' + (currency ? ' · ' + currency : '')} data={dates}
          series={[{ key: 'invoices', label: 'Invoiced sales', color: '#14776b' }]} formatValue={currency ? value => money(value, currency) : undefined}
          reportLink={canReport ? reportLink('sales-register') : undefined} />}
        {charts.includes('volume') && <ActivityChart title="Posted transaction counts"
          data={types.filter(type => data.types.includes(type)).map(type => ({ label: documentLabels[type],
            count: data.totals.find(row => row.type === type && row.currency === currency)?.count ?? 0 }))}
          series={[{ key: 'count', label: 'Documents', color: '#415e8c' }]} />}
      </div>}
      {currency && <div className="report-pair">
        <Card className="workspace-card report-panel"><h2>Transaction totals</h2>
          <div className="table-scroll" role="region" aria-label="Transaction totals" tabIndex={0}><Table className="workspace-table">
            <thead><tr><th>Document type</th><th className="report-number">Count</th><th className="report-number">Posted amount</th></tr></thead>
            <tbody>{types.filter(type => data.types.includes(type)).map(type => {
              const row = data.totals.find(x => x.type === type && x.currency === currency)
              return <tr key={type}><th scope="row">{canReport
                ? <Link className="text-link" to={reportLink(transactionReports[type])}>{documentLabels[type]}</Link> : documentLabels[type]}</th>
                <td className="report-number">{row?.count ?? 0}</td>
                <td className="report-number">{money(row?.total ?? 0, currency)}</td></tr>
            })}</tbody>
          </Table></div>
        </Card>
        {sales && <Card className="workspace-card report-panel"><h2>VAT breakdown</h2><dl className="report-breakdown">
          {([['VATable sales', sales.vatable], ['Zero-rated sales', sales.zeroRated], ['VAT-exempt sales', sales.exempt],
            ['Non-VAT sales', sales.nonVat], ['Output VAT', sales.vat]] as const).map(([name, value]) =>
            <div key={name}><dt>{name}</dt><dd>{money(value, currency)}</dd></div>)}
        </dl></Card>}
      </div>}
      {sales && <div className="report-pair">
        <Rank title="Top customers" rows={data.customers.filter(x => x.key.currency === currency)} currency={currency} />
        <Rank title="Bestselling items by net sales" rows={data.items.filter(x => x.key.currency === currency)} currency={currency} />
      </div>}
      <Card className="workspace-card report-panel"><h2>Recent transactions</h2>
        {canReport && <Link className="text-link" to={'/portal/client/reports/audit?' + new URLSearchParams(
          { from: filters.from, through: filters.through, ...(filters.branch ? { branch: filters.branch } : {}) })}>Open audit trail for this period</Link>}
        {data.recent.length ? <div className="table-scroll" role="region" aria-label="Recent transactions" tabIndex={0}>
          <Table className="workspace-table report-result-table">
            <thead><tr><th>Date</th><th>Document</th><th>Customer</th><th className="report-number">Posted amount</th></tr></thead>
            <tbody>{data.recent.map(row => <tr key={row.id}><td>{row.date}</td>
              <td><Link to={documentPath(row.type, row.id, true)} className="text-link">{row.number}</Link><br />{documentLabels[row.type]}</td>
              <td>{row.customerName}</td><td className="report-number">{money(row.total, row.currency)}</td></tr>)}</tbody>
          </Table>
        </div> : <p>No transactions match the selected dates and branch.</p>}
      </Card>
    </>}
  </section>
}

function Rank({ title, rows, currency }: {
  title: string; rows: CurrencyTotal<{ referenceId: string }>[]; currency: string
}) {
  return <Card className="workspace-card report-panel"><h2>{title}</h2>
    {rows.length ? <ol className="report-ranking">{rows.slice(0, 5).map(row => <li key={row.key.referenceId}>
      <span>{row.label}</span><strong>{money(row.netSales, currency)}</strong>
    </li>)}</ol> : <p>No invoiced sales for the selected filters.</p>}
  </Card>
}
