import { useState, type FormEvent } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useLocation, useNavigate } from 'react-router-dom'
import { Badge, Button, EmptyState, ErrorState, Field, Input, LoadingState, Select } from '@/components/ui'
import { api, apiBlob, errorMessage, manilaDate, manilaTimestamp, sessionQuery } from '@/lib/account-api'
import { ScrollTable } from './connect'
import { AccountShell } from './identity'
import { birAvailability, PortalLayout } from './portals'

const categories = {
  company: 'Taxpayer and registered branches',
  structured: 'Structured invoices',
  documents: 'Committed documents',
  'tax-summary': 'Tax summary',
  reconciliation: 'Reconciliation',
  reporting: 'Reporting history',
  audit: 'Fiscal audit history',
}
type Category = keyof typeof categories
type Grant = { id: string; companyName: string; branchName?: string; subscriberId: string; companyId: string;
  branchId?: string; rdoCode: string; categories: Category[]; canExport: boolean; expiresAt: string }
type RecordPage = { items: Record<string, string | number | null>[]; hasMore: boolean }
type Search = { path: string; category: Category; page: number; canExport: boolean }

export function BirWorkspace() {
  const availability = useQuery(birAvailability)
  const session = useQuery({ ...sessionQuery, enabled: availability.data?.enabled === true })
  const { state } = useLocation()
  const initialRdo = typeof state?.rdo === 'string' && /^[0-9]{3}[A-Z]?$/.test(state.rdo) ? state.rdo : ''
  if (availability.isPending || availability.data?.enabled && session.isPending) return <LoadingState />
  if (!availability.data?.enabled || session.data?.kind !== 'Regulator') return <PortalLayout role="bir" />
  return <RegulatorRecords initialRdo={initialRdo} />
}

function RegulatorRecords({ initialRdo }: { initialRdo: string }) {
  const cache = useQueryClient()
  const navigate = useNavigate()
  const grants = useQuery({ queryKey: ['regulator-grants'], queryFn: () => api<{ items: Grant[] }>('/bir/grants'), retry: false })
  const [grantId, setGrantId] = useState('')
  const [rdoFilter, setRdoFilter] = useState(initialRdo)
  const [search, setSearch] = useState<Search>()
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const eligible = grants.data?.items.filter(item => !rdoFilter || item.rdoCode === rdoFilter) ?? []
  const grant = eligible.find(item => item.id === grantId) ?? eligible[0]
  const results = useQuery({
    queryKey: ['regulator-records', search],
    queryFn: () => api<RecordPage>(search!.path + '&page=' + search!.page),
    enabled: !!search,
    retry: false,
    staleTime: 0,
    gcTime: 0,
  })

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!grant) return
    const form = new FormData(event.currentTarget)
    const category = form.get('category') as Category
    const params = new URLSearchParams({ grantId: grant.id, subscriberId: grant.subscriberId, companyId: grant.companyId })
    for (const field of ['from', 'through', 'rdo']) {
      const value = String(form.get(field) ?? '').trim()
      if (value) params.set(field, value)
    }
    setError('')
    const path = '/bir/records/' + category + '?' + params
    if (search?.path === path && search.page === 1) void results.refetch()
    else setSearch({ path, category, page: 1, canExport: grant.canExport })
  }

  async function signOut() {
    setBusy(true)
    try {
      await api('/auth/logout', 'POST')
      cache.clear()
      navigate('/bir/sign-in', { replace: true })
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }

  async function download() {
    if (!search) return
    setBusy(true)
    setError('')
    try {
      const file = await apiBlob(search.path + '&page=' + search.page + '&export=true', 'GET')
      const url = URL.createObjectURL(file)
      const link = document.createElement('a')
      link.href = url
      link.download = 'efiscal-regulator-' + search.category + '-page-' + search.page + '.json'
      link.click()
      setTimeout(() => URL.revokeObjectURL(url), 1000)
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }

  return <AccountShell title="BIR Read-Only Portal" description="Synthetic regulator workspace for scoped record review." wide>
    <div className="connect-stack">
      <div className="connect-actions"><Badge>Development fixture</Badge><Button variant="light" disabled={busy} onClick={() => void signOut()}>Sign Out</Button></div>
      {rdoFilter && <div className="connect-actions"><span>RDO filter · {rdoFilter}</span>
        <Button variant="light" type="button" onClick={() => { setRdoFilter(''); setSearch(undefined); setError('') }}>Show all assigned RDOs</Button>
      </div>}
      {error && <ErrorState>{error}</ErrorState>}
      {grants.isPending ? <LoadingState label="Loading active grants" /> : grants.isError ? <ErrorState>{errorMessage(grants.error)}</ErrorState> :
        !grant ? <EmptyState title={rdoFilter ? 'No active grants for this RDO' : 'No active grants'}>
          A vendor administrator can assign a company to your regulator account.
        </EmptyState> :
        <form key={grant.id} className="connect-stack" onSubmit={submit}>
          <Field id="regulator-grant" label="Authorized company">
            <Select id="regulator-grant" value={grant.id} onChange={event => { setGrantId(event.target.value); setSearch(undefined); setError('') }}>
              {eligible.map(item => <option key={item.id} value={item.id}>
                {item.companyName}{item.branchName ? ' · ' + item.branchName : ''} · RDO {item.rdoCode} · Expires {manilaTimestamp.format(new Date(item.expiresAt))}
              </option>)}
            </Select>
          </Field>
          <div className="connect-grid">
            <Field id="regulator-rdo" label="Authorized RDO"><Input id="regulator-rdo" name="rdo" value={grant.rdoCode} readOnly /></Field>
            <Field id="regulator-from" label="From business date"><Input id="regulator-from" name="from" type="date" defaultValue={manilaDate()} required /></Field>
            <Field id="regulator-through" label="Through business date"><Input id="regulator-through" name="through" type="date" defaultValue={manilaDate()} required /></Field>
          </div>
          <Field id="regulator-category" label="Record category">
            <Select id="regulator-category" name="category">
              {grant.categories.map(category => <option key={category} value={category}>{categories[category]}</option>)}
            </Select>
          </Field>
          <div><Button type="submit" disabled={results.isFetching}>Search records</Button></div>
        </form>}
      {search && <section className="connect-stack" aria-labelledby="regulator-results">
        <h2 id="regulator-results">{categories[search.category]}</h2>
        {results.isFetching ? <LoadingState label="Searching scoped records" /> : results.isError ? <ErrorState>{errorMessage(results.error)}</ErrorState>
          : results.data && <RegulatorTable key={search.path + search.page} data={results.data} />}
        {results.isSuccess && !results.isFetching && <div className="connect-actions">
          <Button variant="light" disabled={search.page === 1} onClick={() => setSearch({ ...search, page: search.page - 1 })}>Previous</Button>
          <span>Page {search.page}</span>
          <Button variant="light" disabled={!results.data.hasMore} onClick={() => setSearch({ ...search, page: search.page + 1 })}>Next</Button>
          {search.canExport && <Button variant="light" disabled={busy} onClick={() => void download()}>Export this page as JSON</Button>}
        </div>}
      </section>}
    </div>
  </AccountShell>
}

function RegulatorTable({ data }: { data: RecordPage }) {
  if (data.items.length === 0) return <EmptyState title="No records in scope">Choose another authorized period or filter.</EmptyState>
  const columns = Object.keys(data.items[0])
  return <ScrollTable name="Regulator records">
    <thead><tr>{columns.map(column => <th key={column} scope="col">{column === 'vat' ? 'VAT' :
      (column[0].toUpperCase() + column.slice(1)).replace(/([a-z])([A-Z])/g, '$1 $2')}</th>)}</tr></thead>
    <tbody>{data.items.map((row, index) => <tr key={index}>{columns.map(column => <td key={column}>
      {column === 'content' && typeof row[column] === 'string' ?
        <details className="reporting-evidence"><summary>View structured invoice</summary><pre>{row[column]}</pre></details>
        : column === 'at' && typeof row[column] === 'string' ? manilaTimestamp.format(new Date(row[column])) : row[column] ?? '—'}
    </td>)}</tr>)}</tbody>
  </ScrollTable>
}
