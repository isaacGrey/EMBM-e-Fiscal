import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useSearchParams } from 'react-router-dom'
import { Button, Card, ErrorState, Field, LoadingState, Select } from '@/components/ui'
import { InvoicePermitFields, permitValues, type InvoicePermit } from '@/components/invoice-permit-fields'
import { api, errorMessage } from '@/lib/account-api'

type PermitSettings = {
  registeredName: string; permit: InvoicePermit | null; nextInvoiceNumber: string | null
  branches: { id: string; code: string; name: string }[]
  numberingEffectiveFrom: string | null; numberingStatus: string | null
}

export function VendorInvoicePermit() {
  const [params] = useSearchParams()
  const subscriber = params.get('subscriber') ?? ''
  const company = params.get('invoicePermit') ?? ''
  const path = '/vendor/onboarding/' + encodeURIComponent(subscriber) + '/companies/' + encodeURIComponent(company) + '/invoice-permit'
  const [branch, setBranch] = useState('')
  const key = ['vendor-invoice-permit', subscriber, company, branch]
  const cache = useQueryClient()
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)
  const query = useQuery({ queryKey: key, queryFn: () => api<PermitSettings>(path + (branch ? "?branchId=" + encodeURIComponent(branch) : "")), retry: false })
  const permit = query.data?.permit

  async function save(form: FormData) {
    setBusy(true); setError(''); setNotice('')
    try {
      const configureNumbering = form.has('configureNumbering')
      await api<InvoicePermit>(path, 'PUT', {
        expectedRevision: permit?.revision ?? 0, ...permitValues(form),
        configureNumbering, branchId: branch || null,
      })
      await cache.invalidateQueries({ queryKey: key })
      setNotice(configureNumbering ? 'Invoice permit and automatic numbering published.' : 'Invoice permit settings published.')
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }

  return <Card className="workspace-card workspace-stack">
    <Link className="text-link" to="/portal/vendor/companies">Back to Companies</Link>
    <h2>Sales Invoice permit</h2>
    {query.isPending ? <LoadingState /> : query.isError ? <ErrorState>{errorMessage(query.error)}</ErrorState> : <>
      <Field id="permit-branch" label="Authorization scope">
        <Select id="permit-branch" value={branch} disabled={busy} onChange={event => {
          setBranch(event.target.value); setNotice(''); setError('')
        }}>
          <option value="">Company default</option>
          {query.data.branches.map(item => <option key={item.id} value={item.id}>{item.code} · {item.name}</option>)}
        </Select>
      </Field>
      <p>{query.data.registeredName}{permit && ' · Revision ' + permit.revision}</p>
      {query.data.nextInvoiceNumber && <p>Next invoice number <strong>{query.data.nextInvoiceNumber}</strong>
        {' · Series effective ' + query.data.numberingEffectiveFrom}</p>}
      {query.data.numberingStatus && <p>{query.data.numberingStatus}</p>}
      <p>Enter the authorization details from the company’s records. The approved range must match the Sales Invoice numbering setup.</p>
      <form key={branch + (permit?.revision ?? 0)} className="workspace-stack" onSubmit={event => {
        event.preventDefault()
        void save(new FormData(event.currentTarget))
      }}>
        <InvoicePermitFields permit={permit} disabled={busy} />
        <label className="doc-check"><input type="checkbox" name="configureNumbering" disabled={busy} />
          Set up automatic Sales Invoice numbering from this approved range
        </label>
        <div><Button type="submit" disabled={busy}>{busy ? 'Publishing…' : 'Publish invoice permit'}</Button></div>
      </form>
      {notice && <p role="status">{notice}</p>}
      {error && <ErrorState>{error}</ErrorState>}
    </>}
  </Card>
}
