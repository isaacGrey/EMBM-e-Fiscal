import { useState, type FormEvent } from 'react'
import { useQuery } from '@tanstack/react-query'
import { ActivityChart } from '@/components/activity-chart'
import { Button, Card, ErrorState, Field, Input, LoadingState, Select, Table } from '@/components/ui'
import { birApi, birApiBlob, errorMessage } from '@/lib/account-api'
import { recentPeriod } from './accounting-reports'

type RevenueReport = {
  companies: { companyId: string; company: string; currency: string; invoices: number; creditMemos: number;
    sales: number; credits: number; netSales: number }[]
  monthly: { currency: string; month: string; netSales: number }[]
  canExport: boolean
}

export function RegulatorRevenue({ rdo }: { rdo: string }) {
  const [period, setPeriod] = useState(() => recentPeriod(6))
  const [selectedCurrency, setCurrency] = useState('')
  const [exporting, setExporting] = useState(false)
  const [exportError, setExportError] = useState('')
  const path = '/bir/reports/revenue?' + new URLSearchParams({ rdo, ...period })
  const report = useQuery({ queryKey: ['regulator-revenue', path], queryFn: () => birApi<RevenueReport>(path),
    retry: false, staleTime: 0, gcTime: 0 })
  const currencies = [...new Set(report.data?.companies.map(row => row.currency) ?? [])]
  const currency = currencies.includes(selectedCurrency) ? selectedCurrency : currencies[0]
  const companies = report.data?.companies.filter(row => row.currency === currency) ?? []
  const monthly = report.data?.monthly.filter(row => row.currency === currency) ?? []
  const money = (value: number) => new Intl.NumberFormat('en-PH', { style: 'currency', currency,
    minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(value)
  function apply(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const next = { from: String(form.get('from')), through: String(form.get('through')) }
    setExportError('')
    if (next.from === period.from && next.through === period.through) void report.refetch()
    else setPeriod(next)
  }
  async function download() {
    setExporting(true)
    setExportError('')
    try {
      const url = URL.createObjectURL(await birApiBlob(path + '&export=true'))
      const link = document.createElement('a')
      link.href = url
      link.download = 'efiscal-regulator-revenue.xlsx'
      link.click()
      setTimeout(() => URL.revokeObjectURL(url), 1000)
    } catch (failure) { setExportError(errorMessage(failure)) }
    finally { setExporting(false) }
  }

  return <Card className="workspace-card connect-stack">
    <h2>Revenue by company</h2>
    <p>RDO {rdo} · Posted sales after discounts, excluding VAT. Credit Memos reduce net sales.</p>
    <form className="connect-grid" onSubmit={apply}>
      <Field id="revenue-from" label="Revenue from"><Input id="revenue-from" name="from" type="date" defaultValue={period.from} required /></Field>
      <Field id="revenue-through" label="Revenue through"><Input id="revenue-through" name="through" type="date" defaultValue={period.through} required /></Field>
      <div><Button type="submit" disabled={report.isFetching}>Apply dates</Button></div>
    </form>
    {report.isFetching ? <LoadingState label="Loading scoped revenue" /> : report.isError ? <ErrorState>{errorMessage(report.error)}</ErrorState>
      : report.data && <>
        {currency ? <>
          {currencies.length > 1 && <Field id="revenue-currency" label="Revenue currency">
            <Select id="revenue-currency" value={currency} onChange={event => setCurrency(event.target.value)}>
              {currencies.map(code => <option key={code}>{code}</option>)}
            </Select>
          </Field>}
          <ActivityChart title={'Monthly net sales · ' + currency}
            data={monthly.map(row => ({ label: row.month, netSales: row.netSales }))}
            series={[{ key: 'netSales', label: 'Net sales', color: '#245878' }]} formatValue={money} />
          <ActivityChart title={'Top companies by net sales · ' + currency}
            data={companies.slice(0, 8).map(row => ({ id: row.companyId, label: row.company, netSales: row.netSales }))}
            series={[{ key: 'netSales', label: 'Net sales', color: '#2458a5' }]} formatValue={money} />
          <div className="table-scroll" role="region" aria-label="Revenue by company" tabIndex={0}>
            <Table><thead><tr>{['Company', 'Sales Invoices', 'Credit Memos', 'Invoiced sales', 'Credit Memo value', 'Net sales']
              .map(label => <th key={label} scope="col">{label}</th>)}</tr></thead>
              <tbody>{companies.map(row => <tr key={row.companyId}><th scope="row">{row.company}</th>
                <td>{row.invoices}</td><td>{row.creditMemos}</td><td>{money(row.sales)}</td>
                <td>{money(row.credits)}</td><td>{money(row.netSales)}</td>
              </tr>)}</tbody>
            </Table>
          </div>
        </> : <p>No posted sales or Credit Memos for this period.</p>}
        {report.data.canExport && companies.length > 0 && <div>
          <Button variant="light" disabled={exporting} onClick={() => void download()}>Export revenue as Excel</Button>
        </div>}
        {exportError && <ErrorState>{exportError}</ErrorState>}
      </>}
  </Card>
}
