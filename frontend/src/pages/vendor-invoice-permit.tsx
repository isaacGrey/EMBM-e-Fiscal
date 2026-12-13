import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useSearchParams } from 'react-router-dom'
import { Button, Card, ErrorState, Field, Input, LoadingState } from '@/components/ui'
import { api, errorMessage } from '@/lib/account-api'

type Permit = {
  revision: number; permitNumber: string; issuedOn: string; validFrom: string; validThrough: string
  prefix: string; digits: number; firstSerial: number; lastSerial: number; authorityToPrint?: string
  authorityToPrintIssuedOn?: string; accreditationNumber?: string
}
type PermitSettings = {
  registeredName: string; permit: Permit | null; nextInvoiceNumber: string | null
  numberingEffectiveFrom: string | null; numberingStatus: string | null
}

export function VendorInvoicePermit() {
  const [params] = useSearchParams()
  const subscriber = params.get('subscriber') ?? ''
  const company = params.get('invoicePermit') ?? ''
  const path = '/vendor/onboarding/' + encodeURIComponent(subscriber) + '/companies/' + encodeURIComponent(company) + '/invoice-permit'
  const key = ['vendor-invoice-permit', subscriber, company]
  const cache = useQueryClient()
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)
  const query = useQuery({ queryKey: key, queryFn: () => api<PermitSettings>(path), retry: false })
  const fields = [
    ['permitNumber', 'Permit to Issue (PTI) number', 'text', true],
    ['issuedOn', 'PTI issue date', 'date', true],
    ['validFrom', 'Valid from', 'date', true],
    ['validThrough', 'Valid through', 'date', true],
    ['prefix', 'Approved serial prefix', 'text', true],
    ['digits', 'Serial digits', 'number', true],
    ['firstSerial', 'First approved serial', 'number', true],
    ['lastSerial', 'Last approved serial', 'number', true],
    ['authorityToPrint', 'Authority to Print / OCN', 'text', false],
    ['authorityToPrintIssuedOn', 'ATP issue date', 'date', false],
    ['accreditationNumber', 'Accreditation number', 'text', false],
  ] as const
  const permit = query.data?.permit
  const defaults = { prefix: 'SI-', digits: 6, firstSerial: 1 }

  async function save(form: FormData) {
    const value = (name: string) => String(form.get(name) ?? '').trim()
    setBusy(true); setError(''); setNotice('')
    try {
      const configureNumbering = form.has('configureNumbering')
      await api<Permit>(path, 'PUT', {
        expectedRevision: permit?.revision ?? 0, permitNumber: value('permitNumber'), issuedOn: value('issuedOn'),
        validFrom: value('validFrom'), validThrough: value('validThrough'), prefix: value('prefix'),
        digits: Number(value('digits')), firstSerial: Number(value('firstSerial')), lastSerial: Number(value('lastSerial')),
        authorityToPrint: value('authorityToPrint') || null, authorityToPrintIssuedOn: value('authorityToPrintIssuedOn') || null,
        accreditationNumber: value('accreditationNumber') || null,
        configureNumbering,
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
      <p>{query.data.registeredName}{permit && ' · Revision ' + permit.revision}</p>
      {query.data.nextInvoiceNumber && <p>Next company-wide invoice number <strong>{query.data.nextInvoiceNumber}</strong>
        {' · Series effective ' + query.data.numberingEffectiveFrom}</p>}
      {query.data.numberingStatus && <p>{query.data.numberingStatus}</p>}
      <p>Enter the authorization details from the company’s records. The approved range must match the Sales Invoice numbering setup.</p>
      <form key={permit?.revision ?? 0} className="workspace-stack" onSubmit={event => {
        event.preventDefault()
        void save(new FormData(event.currentTarget))
      }}>
        <fieldset className="form-grid" disabled={busy}>
          {fields.map(([name, label, type, required]) => <Field key={name} id={'invoice-permit-' + name} label={label}>
            <Input id={'invoice-permit-' + name} name={name} type={type} required={required}
              maxLength={name === 'prefix' ? 24 : 80} defaultValue={permit?.[name] ?? defaults[name as keyof typeof defaults]}
              min={name === 'digits' ? 6 : type === 'number' ? 1 : undefined}
              max={name === 'digits' ? 12 : type === 'number' ? 999999999999 : undefined} />
          </Field>)}
        </fieldset>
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
