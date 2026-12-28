import { useState, type FormEvent } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useLocation, useNavigate } from 'react-router-dom'
import { Badge, Button, Dialog, DialogContent, EmptyState, ErrorState, Field, Input, LoadingState, Select, Table } from '@/components/ui'
import { birApi, birApiBlob, birSessionQuery, errorMessage, manilaDate, manilaTimestamp } from '@/lib/account-api'
import { WorkspaceAppearance } from '@/components/workspace-appearance'
import { PageLoading } from '@/components/page-loading'
import { ScrollTable } from './connect'
import { AccountShell } from './identity'
import { birAvailability, BirAccessUnavailable } from './portals'
import { RegulatorRevenue } from './regulator-revenue'

const categories = {
  company: 'Taxpayer and registered branches',
  structured: 'Structured invoices',
  documents: 'Committed documents',
  'tax-summary': 'Tax summary',
  reconciliation: 'Reconciliation',
  reporting: 'Reporting history',
  audit: 'Company audit log',
  'sales-orders': 'Sales Orders · commercial records',
  delivery: 'Document delivery and synchronization',
  numbering: 'Numbering series',
  authorizations: 'Regulatory authorizations',
  'master-data': 'Master data',
  users: 'Company users and roles',
  connections: 'Accounting and store connections',
  templates: 'Document and email templates',
}
const masters = [
  ['customers', 'Customers'], ['customer-groups', 'Customer groups'], ['items', 'Items and services'], ['item-categories', 'Item categories'],
  ['units', 'Units'], ['item-units', 'Item conversions'], ['accounts', 'Chart of accounts'], ['tax-groups', 'Tax and withholding groups'],
  ['discount-groups', 'Discount groups'], ['price-lists', 'Price lists'], ['price-entries', 'Price entries'],
  ['payment-terms', 'Payment terms'], ['currencies', 'Currencies'], ['exchange-rates', 'Exchange rates'],
  ['dimensions', 'Accounting dimensions'], ['custom-fields', 'Custom fields'],
]
const currentCategories = ['master-data', 'users', 'connections', 'templates']
type Category = keyof typeof categories
type Grant = { id: string; companyName: string; branchName?: string; subscriberId: string; companyId: string;
  branchId?: string; rdoCode: string; categories: Category[]; canExport: boolean; expiresAt: string }
type RecordPage = { items: Record<string, string | number | boolean | null>[]; hasMore: boolean }
type Search = { path: string; category: Category; page: number; canExport: boolean }
type Preview = { number: string; type: string; date: string; customerName: string; currency: string;
  totals: Record<string, string>; lines: { position: number; description: string; quantity: string; unitPrice: string; discount: string; vat: string; total: string }[] }

export function BirWorkspace() {
  const availability = useQuery(birAvailability)
  const session = useQuery({ ...birSessionQuery, enabled: availability.data?.enabled === true })
  const { state } = useLocation()
  const initialRdo = typeof state?.rdo === 'string' && /^[0-9]{3}[A-Z]?$/.test(state.rdo) ? state.rdo : ''
  if (availability.isPending || availability.data?.enabled &&
    (session.isPending || (session.isFetching && !session.isFetchedAfterMount))) return <PageLoading label="Checking portal access…" />
  if (!availability.data?.enabled || session.data?.kind !== 'Regulator') return <BirAccessUnavailable />
  return <RegulatorRecords initialRdo={initialRdo} userId={session.data.id} />
}

function RegulatorRecords({ initialRdo, userId }: { initialRdo: string; userId: string }) {
  const cache = useQueryClient()
  const navigate = useNavigate()
  const grants = useQuery({ queryKey: ['regulator-grants'], queryFn: () => birApi<{ items: Grant[] }>('/bir/grants'), retry: false })
  const [grantId, setGrantId] = useState('')
  const [rdoFilter, setRdoFilter] = useState(initialRdo)
  const [companySearch, setCompanySearch] = useState('')
  const [selectedCategory, setSelectedCategory] = useState<Category>()
  const [search, setSearch] = useState<Search>()
  const [preview, setPreview] = useState<string>()
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const districts = [...new Set(grants.data?.items.map(item => item.rdoCode))].sort()
  const hasRevenue = grants.data?.items.some(item => item.rdoCode === rdoFilter && item.categories.includes('documents'))
  const queryName = companySearch.trim().toLocaleLowerCase()
  const eligible = grants.data?.items.filter(item => item.rdoCode === rdoFilter &&
    (!queryName || (item.companyName + ' ' + (item.branchName ?? '')).toLocaleLowerCase().includes(queryName))) ?? []
  const grant = eligible.find(item => item.id === grantId) ?? eligible[0]
  const category = selectedCategory && grant?.categories.includes(selectedCategory) ? selectedCategory : grant?.categories[0]
  const results = useQuery({
    queryKey: ['regulator-records', search],
    queryFn: () => birApi<RecordPage>(search!.path + '&page=' + search!.page),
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
    for (const field of ['from', 'through', 'rdo', 'activity', 'q', 'documentType', 'masterKind']) {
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
      await birApi('/auth/logout', 'POST')
      cache.clear()
      navigate('/bir/sign-in', { replace: true })
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }

  async function download(format: 'json' | 'xlsx') {
    if (!search) return
    setBusy(true)
    setError('')
    try {
      const file = await birApiBlob(search.path + '&page=' + search.page + '&export=true&format=' + format)
      const url = URL.createObjectURL(file)
      const link = document.createElement('a')
      link.href = url
      link.download = 'efiscal-regulator-' + search.category + '-page-' + search.page + '.' + format
      link.click()
      setTimeout(() => URL.revokeObjectURL(url), 1000)
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }

  return <AccountShell title="BIR Portal" description="Synthetic regulator workspace for scoped record review." wide>
    <div className="connect-stack">
      <div className="connect-actions"><Badge>Read-only practice portal</Badge><WorkspaceAppearance key={userId} userId={userId} />
        <Button variant="light" disabled={busy} onClick={() => void signOut()}>Sign Out</Button></div>
      <div className="connect-grid">
        <Field id="regulator-rdo-filter" label="Filter companies by RDO"><Select id="regulator-rdo-filter" value={rdoFilter}
          onChange={event => { setRdoFilter(event.target.value); setSearch(undefined); setError('') }}>
          <option value="" disabled>Choose an assigned RDO</option>
          {districts.map(rdo => <option key={rdo} value={rdo}>RDO {rdo}</option>)}
        </Select></Field>
        <Field id="regulator-company-search" label="Find a client company"><Input id="regulator-company-search" type="search"
          value={companySearch} disabled={!rdoFilter} onChange={event => { setCompanySearch(event.target.value); setSearch(undefined); setError('') }} /></Field>
      </div>
      {error && <ErrorState>{error}</ErrorState>}
      {hasRevenue && <RegulatorRevenue key={rdoFilter} rdo={rdoFilter} />}
      {grants.isPending ? <LoadingState label="Loading active grants" /> : grants.isError ? <ErrorState>{errorMessage(grants.error)}</ErrorState> :
        !rdoFilter && districts.length ? <EmptyState title="Choose an assigned RDO">Select the district to see its authorized companies.</EmptyState> :
        !grant ? <EmptyState title={!grants.data.items.length ? 'No active grants' : queryName ? 'No matching client companies' : 'No active grants for this RDO'}>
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
          {category === 'documents' && <Field id="regulator-document-type" label="Transaction type">
            <Select id="regulator-document-type" name="documentType">
              <option value="">Invoices and Credit Memos</option><option value="SalesInvoice">Sales Invoices</option>
              <option value="CreditMemo">Credit Memos</option>
            </Select>
          </Field>}
          <div className="connect-grid">
            <Field id="regulator-rdo" label="Authorized RDO"><Input id="regulator-rdo" name="rdo" value={grant.rdoCode} readOnly /></Field>
            {category && currentCategories.includes(category) ? <>
              <input type="hidden" name="from" value={manilaDate()} /><input type="hidden" name="through" value={manilaDate()} />
              <p>Company-wide records as of today.</p>
            </> : <>
              <Field id="regulator-from" label="From business date"><Input id="regulator-from" name="from" type="date" defaultValue={manilaDate()} required /></Field>
              <Field id="regulator-through" label="Through business date"><Input id="regulator-through" name="through" type="date" defaultValue={manilaDate()} required /></Field>
            </>}
          </div>
          <Field id="regulator-category" label="Record category">
            <Select id="regulator-category" name="category" value={category}
              onChange={event => { setSelectedCategory(event.target.value as Category); setSearch(undefined) }}>
              {grant.categories.map(category => <option key={category} value={category}>{categories[category]}</option>)}
            </Select>
          </Field>
          {category === 'master-data' && <Field id="regulator-master-kind" label="Master record type">
            <Select id="regulator-master-kind" name="masterKind"><option value="">All master records</option>
              {masters.map(([value, label]) => <option key={value} value={value}>{label}</option>)}
            </Select>
          </Field>}
          {category === 'audit' && <div className="connect-grid">
            <Field id="regulator-audit-activity" label="Activity type"><Select id="regulator-audit-activity" name="activity">
              <option value="">All activity</option><option value="session">Sign-in and sign-out</option>
              <option value="navigation">Tab visits</option>
              <option value="access">Company access</option><option value="action">Completed actions</option>
            </Select></Field>
            <Field id="regulator-audit-search" label="Search audit events"><Input id="regulator-audit-search" name="q" type="search"
              maxLength={100} placeholder="User, action or document number" /></Field>
          </div>}
          <div><Button type="submit" disabled={results.isFetching}>Search records</Button></div>
        </form>}
      {search && <section className="connect-stack" aria-labelledby="regulator-results">
        <h2 id="regulator-results">{categories[search.category]}</h2>
        {results.isFetching ? <LoadingState label="Searching scoped records" /> : results.isError ? <ErrorState>{errorMessage(results.error)}</ErrorState>
          : results.data && <RegulatorTable key={search.path + search.page} data={results.data} audit={search.category === 'audit'}
            openDocument={['documents', 'sales-orders'].includes(search.category) || search.category === 'audit' && grant?.categories.includes('documents') ? (id, date) => {
              const params = new URLSearchParams(search.path.split('?')[1])
              params.set('documentId', id)
              if (date) { params.set('from', date); params.set('through', date) }
              const category = search.category === 'audit' ? 'documents' : search.category
              params.delete('q'); params.delete('activity')
              setPreview('/bir/records/' + category + '?' + params)
            } : undefined} />}
        {results.isSuccess && !results.isFetching && <div className="connect-actions">
          <Button variant="light" disabled={search.page === 1} onClick={() => setSearch({ ...search, page: search.page - 1 })}>Previous</Button>
          <span>Page {search.page}</span>
          <Button variant="light" disabled={!results.data.hasMore} onClick={() => setSearch({ ...search, page: search.page + 1 })}>Next</Button>
          {search.canExport && <>
            <Button variant="light" disabled={busy} onClick={() => void download('xlsx')}>Export this page as Excel</Button>
            <Button variant="light" disabled={busy} onClick={() => void download('json')}>Export this page as JSON</Button>
          </>}
        </div>}
      </section>}
      {preview && <RegulatorDocumentPreview path={preview} close={() => setPreview(undefined)} />}
    </div>
  </AccountShell>
}

const auditLabels: Record<string, string> = { UserSignedIn: 'Signed in to eFiscal', UserSignedOut: 'Signed out of eFiscal',
  CompanyRecordAccessed: 'Viewed company records', CompanyActionCompleted: 'Completed company action', CompanyContextSelected: 'Opened company or branch',
  CompanyTabVisited: 'Visited workspace tab' }

function RegulatorTable({ data, audit, openDocument }: {
  data: RecordPage; audit: boolean; openDocument?: (id: string, date: string) => void
}) {
  if (data.items.length === 0) return <EmptyState title="No records in scope">Choose another authorized period or filter.</EmptyState>
  if (audit) return <ScrollTable name="Company audit events">
    <thead><tr>{['Time · Manila', 'User', 'Activity', 'Branch', 'Resource or document', 'HTTP result'].map(label =>
      <th key={label} scope="col">{label}</th>)}</tr></thead>
    <tbody>{data.items.map(row => {
      const endpoint = typeof row.endpoint === 'string' ? row.endpoint
        .replace(/^\/api\/workspace\/[^/]+\/companies\/[^/]+\/?/, '')
        .replace(/\{([^}:]+)(?::[^}]+)?\}/g, '[$1]') || 'Company profile' : null
      const open = typeof row.documentId === 'string' && openDocument ? () => openDocument(row.documentId as string, String(row.documentDate ?? '')) : undefined
      return <tr key={String(row.id)} className={open ? 'document-drilldown' : undefined} onDoubleClick={open}>
        <td>{manilaTimestamp.format(new Date(String(row.at)))}</td><td>{row.actor}</td>
        <td>{auditLabels[String(row.action)] ?? String(row.action).replace(/([a-z])([A-Z])/g, '$1 $2').replaceAll('.', ' · ')}</td>
        <td>{row.branch ?? 'Company-wide'}</td><td>{open ? <button type="button" className="text-link" onClick={open}>{row.documentNumber}</button> : row.documentNumber ?? endpoint ?? '—'}</td>
        <td>{[row.method, row.statusCode].filter(value => value != null).join(' ') || '—'}</td>
      </tr>
    })}</tbody>
  </ScrollTable>
  const columns = Object.keys(data.items[0]).filter(column => column !== 'id' && column !== 'branchId')
  return <ScrollTable name="Regulator records">
    <thead><tr>{columns.map(column => <th key={column} scope="col">{column === 'vat' ? 'VAT' :
      (column[0].toUpperCase() + column.slice(1)).replace(/([a-z])([A-Z])/g, '$1 $2')}</th>)}</tr></thead>
    <tbody>{data.items.map((row, index) => <tr key={index} className={openDocument ? 'document-drilldown' : undefined}
      onDoubleClick={openDocument && typeof row.id === 'string' ? () => openDocument(row.id as string, String(row.date ?? '')) : undefined}>{columns.map(column => <td key={column}>
      {column === 'number' && openDocument && typeof row.id === 'string' ?
        <button type="button" className="text-link" onClick={() => openDocument(row.id as string, String(row.date ?? ''))}>{row[column]}</button>
        : column === 'content' && typeof row[column] === 'string' ?
        <details className="reporting-evidence"><summary>View structured invoice</summary><pre>{row[column]}</pre></details>
        : column === 'at' && typeof row[column] === 'string' ? manilaTimestamp.format(new Date(row[column]))
        : typeof row[column] === 'boolean' ? row[column] ? 'Yes' : 'No' : row[column] ?? '—'}
    </td>)}</tr>)}</tbody>
  </ScrollTable>
}

function RegulatorDocumentPreview({ path, close }: { path: string; close: () => void }) {
  const query = useQuery({ queryKey: ['regulator-document', path], queryFn: () => birApi<{ items: Preview[] }>(path), retry: false, gcTime: 0 })
  const document = query.data?.items[0]
  return <Dialog open onOpenChange={open => { if (!open) close() }}>
    <DialogContent title={document?.number ?? 'Transaction preview'} description="Committed transaction · Read only">
      {query.isPending ? <LoadingState /> : query.isError ? <ErrorState>{errorMessage(query.error)}</ErrorState> : document && <>
        <p>{document.customerName} · {document.date} · {document.currency}</p>
        <Table aria-label="Committed line items">
          <thead><tr>{['Item', 'Quantity', 'Rate', 'Discount', 'VAT', 'Total'].map(label => <th key={label} scope="col">{label}</th>)}</tr></thead>
          <tbody>{document.lines.map(line => <tr key={line.position}><td>{line.description}</td><td>{line.quantity}</td>
            <td>{line.unitPrice}</td><td>{line.discount}</td><td>{line.vat}</td><td>{line.total}</td></tr>)}</tbody>
        </Table>
        <p>Total {document.currency} {document.totals.total}</p>
      </>}
    </DialogContent>
  </Dialog>
}
