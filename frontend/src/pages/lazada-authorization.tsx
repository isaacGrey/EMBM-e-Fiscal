import { useRef, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Button, Card, ErrorState, Field, Input, LoadingState, Select } from '@/components/ui'
import { api, errorMessage, manilaTimestamp } from '@/lib/account-api'

type Seller = { sellerId: string; authorized: boolean; expiresAt: string | null; canRefresh: boolean; canDisconnect: boolean }

export function LazadaAuthorization({ base }: { base: string }) {
  const [selected, setSelected] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const callback = useRef<HTMLInputElement>(null)
  const cache = useQueryClient()
  const key = ['lazada-authorization', base]
  const query = useQuery({ queryKey: key, queryFn: () => api<{ sellers: Seller[] }>(base), retry: false })
  const seller = query.data?.sellers.find(row => row.sellerId === selected) ?? query.data?.sellers[0]

  async function run(operation: 'exchange' | 'refresh' | 'disconnect', callbackUrl?: string) {
    if (!seller) return
    setBusy(true)
    setError('')
    try {
      await api(base + '/' + encodeURIComponent(seller.sellerId) + '/' + operation, 'POST', callbackUrl ? { callbackUrl } : undefined)
      await cache.invalidateQueries({ queryKey: key })
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }
  return <Card className="workspace-card connect-stack">
    <h3>Lazada seller authorization</h3>
    {query.isPending ? <LoadingState label="Loading assigned sellers…" /> : query.isError ? <ErrorState>{errorMessage(query.error)}</ErrorState> :
      seller && <>
        <Field id="lazada-seller" label="Assigned Philippine seller"><Select id="lazada-seller" value={seller.sellerId} disabled={busy}
          onChange={event => { setSelected(event.target.value); setError(''); if (callback.current) callback.current.value = '' }}>
          {query.data.sellers.map(row => <option key={row.sellerId} value={row.sellerId}>{row.sellerId}</option>)}
        </Select></Field>
        <p>{seller.authorized ? 'Authorized' : seller.expiresAt ? 'Authorization expired' : 'Authorization required'}
          {seller.expiresAt && ' · Access expires ' + manilaTimestamp.format(new Date(seller.expiresAt))}</p>
        <p>Sign in on Lazada and paste the full address you land on after authorizing.</p>
        <div><Button asChild variant="light"><a href={'/api' + base + '/' + encodeURIComponent(seller.sellerId) + '/start'}
          target="_blank" rel="noreferrer">Open Lazada authorization</a></Button></div>
        <form className="connect-grid" onSubmit={event => {
          event.preventDefault()
          const value = callback.current?.value.trim()
          if (!value || !callback.current) return
          callback.current.value = ''
          void run('exchange', value)
        }}>
          <Field id="lazada-callback" label="Lazada callback URL"><Input ref={callback} id="lazada-callback" type="password"
            autoComplete="off" maxLength={4096} required disabled={busy} /></Field>
          <div><Button type="submit" disabled={busy}>Exchange code</Button></div>
        </form>
        <div className="connect-actions">
          {seller.canRefresh && <Button type="button" variant="light" disabled={busy}
            onClick={() => void run('refresh')}>Refresh authorization</Button>}
          {seller.canDisconnect && <Button type="button" variant="light" disabled={busy}
            onClick={() => void run('disconnect')}>Remove local authorization</Button>}
        </div>
        {busy && <p role="status">Updating seller authorization…</p>}
        {error && <ErrorState>{error}</ErrorState>}
      </>}
  </Card>
}
