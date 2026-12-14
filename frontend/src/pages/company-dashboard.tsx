import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { ActivityChart } from '@/components/activity-chart'
import { Button, Card, ErrorState, Field, LoadingState, Select, Table } from '@/components/ui'
import { api, errorMessage } from '@/lib/account-api'
import { documentLabels, documentPath, type DocumentType } from '@/lib/document-api'
import { PeriodFields, recentPeriod } from './accounting-reports'

type CurrencyTotal<Key> = { key: Key; label: string; grossSales: number; discount: number; credits: number; netSales: number
  vat: number; vatable: number; exempt: number; zeroRated: number; nonVat: number; quantity: number }
type Dashboard = {
  credits: number; types: DocumentType[]; revenue: CurrencyTotal<string>[]
  monthly: CurrencyTotal<{ currency: string; month: number }>[]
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

export function CompanyDashboard({ base, branch, branches }: { base: string; branch?: string; branches: { id: string; name: string }[] }) {
  const initial = recentPeriod(6)
  const [filters, setFilters] = useState({ ...initial, branch: branch ?? '' })
  const [selectedCurrency, setCurrency] = useState('')
  const params = new URLSearchParams(filters)
  if (!filters.branch) params.delete('branch')
  if (selectedCurrency) params.set('currency', selectedCurrency)
  const query = useQuery({ queryKey: ['company-dashboard', base, params.toString()], retry: false, placeholderData: previous => previous,
    queryFn: () => api<Dashboard>(base + '/reports/dashboard?' + params) })
  const data = query.data
  const currencies = [...new Set([...data?.revenue.map(row => row.key) ?? [], ...data?.totals.map(row => row.currency) ?? []])]
  const currency = currencies.includes(selectedCurrency) ? selectedCurrency : data?.revenue[0]?.key ?? currencies[0]
  const sales = data?.revenue.find(row => row.key === currency)
  const monthValues = new Map(data?.monthly.filter(row => row.key.currency === currency).map(row => [row.key.month, row.netSales]))
  const dates = []
  if (sales) {
    const month = new Date(filters.from.slice(0, 7) + '-01T00:00:00Z')
    const last = new Date(filters.through + 'T00:00:00Z')
    while (month <= last) {
      const key = month.getUTCFullYear() * 100 + month.getUTCMonth() + 1
      dates.push({ label: monthName.format(month), netSales: monthValues.get(key) ?? 0 })
      month.setUTCMonth(month.getUTCMonth() + 1)
    }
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
        <PeriodFields prefix="dashboard" initial={initial} branch={branch} branches={branches} />
        <div className="report-filter-button"><Button type="submit">Apply filters</Button></div>
      </form>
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
      {sales && <ActivityChart title={'Monthly net sales · ' + currency} data={dates}
        series={[{ key: 'netSales', label: 'Net sales', color: '#245878' }]} formatValue={value => money(value, currency)} />}
      {currency && <div className="report-pair">
        <Card className="workspace-card report-panel"><h2>Transaction totals</h2>
          <div className="table-scroll" role="region" aria-label="Transaction totals" tabIndex={0}><Table className="workspace-table">
            <thead><tr><th>Document type</th><th className="report-number">Count</th><th className="report-number">Posted amount</th></tr></thead>
            <tbody>{types.filter(type => data.types.includes(type)).map(type => {
              const row = data.totals.find(x => x.type === type && x.currency === currency)
              return <tr key={type}><th scope="row">{documentLabels[type]}</th><td className="report-number">{row?.count ?? 0}</td>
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
