import { useState, type FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { Button, Card, ErrorState, Field, Input, LoadingState, Select, Table } from '@/components/ui'
import { api, errorMessage, manilaDate } from '@/lib/account-api'
import { connectRoot } from '@/lib/connect-api'
import { documentsRoot } from '@/lib/document-api'

type Shop = { id: string; name: string; lastSyncedAt: string | null; orders: number; paidOrders: number; paidOrderValue: number; completedRefunds?: number }
type Sale = { id: string; shopId: string; orderId: string; date: string; status: string; total: number | null; invoiceReference?: string; refunds?: { id: string; status: string }[] }
type ShopeeRefund = { sourceOrderId: string; shopId: string; orderId: string; returnId: string; amount: number; status: string; paid: boolean }
type Sales = { enabled: false } | { enabled: true; autoSyncMinutes: number; from: string; through: string; shops: Shop[]; items: Sale[]; totalOrders: number;
  refunds?: ShopeeRefund[]; refundsEnabled?: boolean; canReviewRefunds?: boolean }
type SyncResult = { imported: number; updated: number; alreadyPresent: number }
const php = new Intl.NumberFormat('en-PH', { style: 'currency', currency: 'PHP' })

export function MarketplaceSales({ base, provider }: { base: string; provider: 'shopee' | 'tiktok' }) {
  const refunds = provider === 'tiktok'
  const name = refunds ? 'TikTok Shop' : 'Shopee'
  const path = base + '/' + provider
  const today = manilaDate()
  const [dates, setDates] = useState({ from: '', through: '' })
  const [shop, setShop] = useState('')
  const cache = useQueryClient()
  const filters = new URLSearchParams(Object.entries(dates).filter(([, value]) => value))
  const query = useQuery({ queryKey: ['marketplace-sales', path, dates],
    queryFn: () => api<Sales>(path + '/sales?' + filters), retry: false,
    refetchInterval: ({ state }) => state.data?.enabled && state.data.autoSyncMinutes > 0 ? 30_000 : false })
  const sync = useMutation({
    mutationFn: (id: string) => api<SyncResult>(path + '/sync/' + encodeURIComponent(id) + '?' + filters, 'POST'),
    onSuccess: () => cache.invalidateQueries({ queryKey: ['marketplace-sales', path] }),
  })
  const data = query.data
  const shops = data?.enabled ? data.shops : []
  const selected = shops.find(row => row.id === shop) ?? shops[0]
  const items = data?.enabled ? data.items.filter(row => row.shopId === selected?.id) : []
  const shopeeRefunds = data?.enabled ? data.refunds?.filter(row => row.shopId === selected?.id) : undefined
  function changeDates(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    setDates({ from: String(form.get('from') ?? ''), through: String(form.get('through') ?? '') })
    sync.reset()
  }
  return <Card className="workspace-card connect-stack">
    <Link className="text-link" to={connectRoot + '/marketplace/' + provider}>Back to {name}</Link>
    <h2>{name} seller sales</h2>
    <p>{refunds ? 'Development Shop orders and refund status. Paid order value is the customer order total before refunds.'
      : 'Philippine sandbox orders. Paid order value shows customer totals before refunds and marketplace fees.'}</p>
    {(data?.enabled || dates.from) && <form onSubmit={changeDates} className="connect-grid">
      <Field id="seller-sales-from" label="From"><Input id="seller-sales-from" name="from" type="date" max={today} defaultValue={dates.from || (data?.enabled ? data.from : today)} required /></Field>
      <Field id="seller-sales-through" label="Through"><Input id="seller-sales-through" name="through" type="date" max={today} defaultValue={dates.through || (data?.enabled ? data.through : today)} required /></Field>
      <div><Button variant="light" type="submit" disabled={sync.isPending}>Apply dates</Button></div>
    </form>}
    {query.isPending ? <LoadingState label="Loading seller sales…" /> :
      query.isError ? <ErrorState>{errorMessage(query.error)}</ErrorState> :
      !data?.enabled ? <p>No {name} sandbox shop is assigned to this company.</p> :
      <>
        <div className="connect-grid">
          <Field id="seller-sales-shop" label="Authorized shop">
            <Select id="seller-sales-shop" value={selected?.id ?? ''} onChange={event => {setShop(event.target.value); sync.reset()}}>
              {shops.map(row => <option key={row.id} value={row.id}>{row.name}</option>)}
            </Select>
          </Field>
          <div><Button onClick={() => selected && sync.mutate(selected.id)} disabled={!selected || sync.isPending}>
            {sync.isPending ? 'Syncing…' : refunds || data.refundsEnabled ? 'Sync orders and refunds' : 'Sync orders'}
          </Button></div>
        </div>
        {!refunds && <p>Manual sync supports up to 15 days at a time.</p>}
        {data.autoSyncMinutes > 0 && <p>Automatic sync runs every {data.autoSyncMinutes} {data.autoSyncMinutes === 1 ? 'minute' : 'minutes'} and checks the last seven Manila business dates.</p>}
        {selected?.lastSyncedAt && <p>Last successful sync <time dateTime={selected.lastSyncedAt}>
          {new Date(selected.lastSyncedAt).toLocaleString('en-PH', { timeZone: 'Asia/Manila', dateStyle: 'medium', timeStyle: 'short' })}
        </time> (Manila time)</p>}
        {sync.error && <ErrorState>{errorMessage(sync.error)}</ErrorState>}
        {sync.data && <p role="status">{sync.data.imported} new, {sync.data.updated} updated, {sync.data.alreadyPresent} already current.</p>}
        {selected && <dl className="connect-grid">
          <div><dt>Orders</dt><dd>{selected.orders}</dd></div>
          <div><dt>Paid orders</dt><dd>{selected.paidOrders}</dd></div>
          <div><dt>Paid order value</dt><dd>{php.format(selected.paidOrderValue)}</dd></div>
          {refunds && <div><dt>Completed refunds</dt><dd>{selected.completedRefunds}</dd></div>}
        </dl>}
        {items.length ? <div className="connect-table" role="region" aria-label={name + ' orders'} tabIndex={0}><Table>
          <thead><tr><th>Order</th><th>Business date</th><th>Status</th><th>Order total</th>
            {refunds ? <th>Linked refunds</th> : <th>Invoice external reference</th>}</tr></thead>
          <tbody>{items.map(row => <tr key={row.id}>
            <td>{row.orderId}</td><td>{row.date}</td>
            <td>{row.status.replaceAll('_', ' ')}</td><td>{row.total == null ? '—' : php.format(row.total)}</td>
            {refunds ? <td>{row.refunds?.length ? row.refunds.map(refund => <div key={refund.id}>{refund.id} · {refund.status.replaceAll('_', ' ')}</div>) : '—'}</td>
              : <td>{row.invoiceReference}</td>}
          </tr>)}</tbody></Table></div> : <p>No orders for this shop and date range.</p>}
        {data.totalOrders > data.items.length && <p>The table shows the latest {data.items.length} orders across the company. Shorten the date range to see other orders.</p>}
        {!refunds && (data.refundsEnabled || !!shopeeRefunds?.length) && <section className="connect-stack">
          <h3>Refunds</h3>
          {shopeeRefunds?.length ? <div className="connect-table" role="region" aria-label="Shopee refunds" tabIndex={0}><Table>
            <thead><tr><th>Return number</th><th>Original order</th><th>Status</th><th>Refund amount</th>{data.canReviewRefunds && <th>Credit Memo</th>}</tr></thead>
            <tbody>{shopeeRefunds.map(refund => <tr key={refund.returnId}>
              <td>{refund.returnId}</td><td>{refund.orderId}</td><td>{refund.status.replaceAll('_', ' ')}</td><td>{php.format(refund.amount)}</td>
              {data.canReviewRefunds && <td>{refund.paid && <Link className="text-link" to={documentsRoot + '/CreditMemo/new?' + new URLSearchParams({
                shopeeOrder: refund.sourceOrderId, shopeeRefund: refund.returnId,
              })}>Review Credit Memo</Link>}</td>}
            </tr>)}</tbody>
          </Table></div> : <p>No refund updates for this shop and date range.</p>}
        </section>}
      </>}
  </Card>
}
