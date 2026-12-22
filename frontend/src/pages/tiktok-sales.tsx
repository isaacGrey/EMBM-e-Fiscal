import { useState, type FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { Button, Card, ErrorState, Field, Input, LoadingState, Select, Table } from '@/components/ui'
import { api, errorMessage, manilaDate } from '@/lib/account-api'
import { connectRoot } from '@/lib/connect-api'

type Shop = { id: string; name: string; lastSyncedAt: string | null; orders: number; paidOrders: number; paidOrderValue: number; completedRefunds: number }
type Sale = { id: string; shopId: string; orderId: string; date: string; status: string; total: number | null; refunds: { id: string; status: string }[] }
type Sales = { enabled: false } | { enabled: true; autoSyncMinutes: number; from: string; through: string; shops: Shop[]; items: Sale[]; totalOrders: number }
type SyncResult = { imported: number; updated: number; alreadyPresent: number }
const php = new Intl.NumberFormat('en-PH', { style: 'currency', currency: 'PHP' })

export function TikTokSales({ base }: { base: string }) {
  const today = manilaDate()
  const [dates, setDates] = useState({ from: '', through: '' })
  const [shop, setShop] = useState('')
  const cache = useQueryClient()
  const filters = new URLSearchParams(Object.entries(dates).filter(([, value]) => value))
  const query = useQuery({ queryKey: ['tiktok-sales', base, dates],
    queryFn: () => api<Sales>(base + '/tiktok/sales?' + filters), retry: false,
    refetchInterval: ({ state }) => state.data?.enabled && state.data.autoSyncMinutes > 0 ? 30_000 : false })
  const sync = useMutation({
    mutationFn: (id: string) => api<SyncResult>(base + '/tiktok/sync/' + encodeURIComponent(id) + '?' + filters, 'POST'),
    onSuccess: () => cache.invalidateQueries({ queryKey: ['tiktok-sales', base] }),
  })
  const data = query.data
  const shops = data?.enabled ? data.shops : []
  const selected = shops.find(row => row.id === shop) ?? shops[0]
  const items = data?.enabled ? data.items.filter(row => row.shopId === selected?.id) : []
  function changeDates(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    setDates({ from: String(form.get('from') ?? ''), through: String(form.get('through') ?? '') })
    sync.reset()
  }
  return <Card className="workspace-card connect-stack">
    <Link className="text-link" to={connectRoot + '/marketplace/tiktok'}>Back to TikTok Shop</Link>
    <h2>TikTok Shop seller sales</h2>
    <p>Development Shop orders and refund status. Paid order value is the customer order total before refunds.</p>
    {(data?.enabled || dates.from) && <form onSubmit={changeDates} className="connect-grid">
      <Field id="tiktok-sales-from" label="From"><Input id="tiktok-sales-from" name="from" type="date" max={today} defaultValue={dates.from || (data?.enabled ? data.from : today)} required /></Field>
      <Field id="tiktok-sales-through" label="Through"><Input id="tiktok-sales-through" name="through" type="date" max={today} defaultValue={dates.through || (data?.enabled ? data.through : today)} required /></Field>
      <div><Button variant="light" type="submit" disabled={sync.isPending}>Apply dates</Button></div>
    </form>}
    {query.isPending ? <LoadingState label="Loading seller sales…" /> :
      query.isError ? <ErrorState>{errorMessage(query.error)}</ErrorState> :
      !data?.enabled ? <p>No TikTok Development Shop is assigned to this company.</p> :
      <>
        <div className="connect-grid">
          <Field id="tiktok-sales-shop" label="Authorized shop">
            <Select id="tiktok-sales-shop" value={selected?.id ?? ''} onChange={event => {setShop(event.target.value); sync.reset()}}>
              {shops.map(row => <option key={row.id} value={row.id}>{row.name}</option>)}
            </Select>
          </Field>
          <div><Button onClick={() => selected && sync.mutate(selected.id)} disabled={!selected || sync.isPending}>
            {sync.isPending ? 'Syncing…' : 'Sync orders and refunds'}
          </Button></div>
        </div>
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
          <div><dt>Completed refunds</dt><dd>{selected.completedRefunds}</dd></div>
        </dl>}
        {items.length ? <div className="connect-table" role="region" aria-label="TikTok Shop orders" tabIndex={0}><Table>
          <thead><tr><th>Order</th><th>Business date</th><th>Status</th><th>Order total</th><th>Linked refunds</th></tr></thead>
          <tbody>{items.map(row => <tr key={row.id}>
            <td>{row.orderId}</td><td>{row.date}</td>
            <td>{row.status.replaceAll('_', ' ')}</td><td>{row.total == null ? '—' : php.format(row.total)}</td>
            <td>{row.refunds.length ? row.refunds.map(refund => <div key={refund.id}>{refund.id} · {refund.status.replaceAll('_', ' ')}</div>) : '—'}</td>
          </tr>)}</tbody></Table></div> : <p>No orders for this shop and date range.</p>}
        {data.totalOrders > data.items.length && <p>The table shows the latest {data.items.length} orders across the company. Shorten the date range to see other orders.</p>}
      </>}
  </Card>
}
