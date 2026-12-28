import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate, useSearchParams } from 'react-router-dom'
import { ArrowDown, ArrowUp, ChevronRight, ClipboardList, FileMinus2, Plus, ReceiptText } from 'lucide-react'
import { SerialInput } from '@/components/invoice-permit-fields'
import { Badge, Button, Card, ErrorState, Field, Input, LoadingState, Select, Table } from '@/components/ui'
import { api, errorMessage, manilaDate, manilaTimestamp } from '@/lib/account-api'
import {
  documentLabels, documentPath, documentsRoot, documentTypes, statusName, transactionNumber, type Choice, type DeliveryAttempt, type DocumentOptions,
  type DocumentReceipt, type DocumentRegisterData, type DocumentType, type ShopeeRefundReview,
} from '@/lib/document-api'
import { Reference } from './master-fields'
import { DocumentForm } from './document-form'
import { DocumentViewer } from './document-viewer'
import './documents.css'

export const queryRoot = (base: string) => ['fiscal-documents', base]

const transactionChoices = [
  { type: 'SalesOrder', icon: ClipboardList, permission: 'SalesOrder', description: 'Record a customer order for later invoicing.' },
  { type: 'SalesInvoice', icon: ReceiptText, permission: 'Invoice', description: 'Bill a customer for goods or services.' },
  { type: 'CreditMemo', icon: FileMinus2, permission: 'CreditMemo', description: 'Credit part or all of a committed invoice.' },
] as const

export function DocumentsWorkspace({ base, companyPath, section, branch, grants }: {
  base: string; companyPath: string; section: string; branch?: string; grants: string[]
}) {
  const navigate = useNavigate()
  const [params] = useSearchParams()
  const report = params.get('view') === 'report'
  const segments = section.split('/')
  const view = segments[1]
  const selected = segments[2]
  const type = documentTypes.find(item => item === view)
  const options = useQuery({ queryKey: [...queryRoot(base), 'options', type],
    queryFn: () => api<DocumentOptions>(base + '/' + type + '/options'), enabled: !!type, retry: false })
  const shopeeOrder = params.get('shopeeOrder') ?? ''
  const shopeeRefund = params.get('shopeeRefund') ?? ''
  const refundEntry = type === 'CreditMemo' && selected === 'new' && !!(shopeeOrder || shopeeRefund)
  const refund = useQuery({ queryKey: [...queryRoot(base), 'shopee-refund', shopeeOrder, shopeeRefund],
    queryFn: () => api<ShopeeRefundReview>(base + '/shopee-refund/' + encodeURIComponent(shopeeOrder) + '/' + encodeURIComponent(shopeeRefund)),
    enabled: refundEntry && options.data?.canWrite === true, retry: false, staleTime: 0 })
  if (view === 'numbering') return grants.includes('Company.Manage')
    ? <Numbering key={base + params.toString()} base={base} initialType={documentTypes.find(value => value === params.get('type'))}
      initialBranch={params.get('branch') ?? ''} initialDate={params.get('date') ?? ''} />
    : <ErrorState>Ask your EMBM vendor administrator about document numbering.</ErrorState>
  if (view === 'delivery') return <DeliveryHistory base={base} />
  if (!type) {
    const choices = transactionChoices.filter(choice => grants.includes(choice.permission + '.View'))
    return choices.length ? <div className="transaction-choices" aria-label="Transaction types">
      {choices.map(({ type, icon: Icon, description }) => <Link className="card workspace-card transaction-choice" key={type}
        to={documentsRoot + '/' + type} aria-labelledby={'sales-card-' + type}>
        <Icon size={20} aria-hidden="true" /><h2 id={'sales-card-' + type}>{documentLabels[type]}</h2><p>{description}</p>
        <p className="doc-note">{type === 'SalesOrder' ? 'Save · 0 credits' : 'Save & Send'}</p>
      </Link>)}
    </div> : <ErrorState>Documents are unavailable for your role.</ErrorState>
  }
  if (options.isPending) return <LoadingState label="Loading document options…" />
  if (options.isError) return <ErrorState>{errorMessage(options.error)}</ErrorState>
  if (refundEntry && options.data.canWrite) {
    if (refund.isPending) return <LoadingState label="Matching Shopee refund…" />
    if (refund.isError) return <ErrorState>{errorMessage(refund.error)}</ErrorState>
    if (!refund.data.ready || !refund.data.invoiceId) return <Card className="workspace-card doc-stack">
      <h2>Shopee refund {refund.data.evidence.returnId}</h2><p>{refund.data.message}</p>
      {refund.data.creditMemoId && <Link className="text-link" to={documentsRoot + '/CreditMemo/' + refund.data.creditMemoId}>View Credit Memo</Link>}
      <Link className="text-link" to="/portal/client/integrations/shopee-sales">Back to Shopee sales</Link>
    </Card>
  }
  if (selected === 'new') return options.data.canWrite
    ? <DocumentForm key={base + type + (branch ?? '') + (params.get('externalSource') ?? '') + (params.get('historicalInvoice') ?? '') + shopeeOrder + shopeeRefund}
      base={base} master={companyPath + '/master-data'} type={type} options={options.data}
      branch={branch} canManageCompany={grants.includes('Company.Manage')} source={refund.data?.invoiceId ?? params.get('source') ?? ''}
      externalKey={refundEntry ? '' : params.get('externalSource') ?? ''} historicalReference={refundEntry ? '' : params.get('historicalInvoice') ?? ''}
      shopeeRefund={refundEntry && refund.data ? { sourceOrderId: shopeeOrder, ...refund.data.evidence, items: refund.data.items ?? [] } : undefined}
      onCommitted={doc => navigate(documentsRoot + '/' + doc.type + '/' + doc.id, { replace: true })} />
    : <ErrorState>Document creation is unavailable for this role.</ErrorState>
  if (selected) return <DocumentViewer key={selected} base={base} type={type} id={selected} readOnly={report} />
  return <Register key={base + type} base={base} master={companyPath + '/master-data'} type={type} options={options.data} report={report} />
}

const registerColumns = [
  ['number', 'Number'], ['date', 'Date'], ['customer', 'Customer'], ['total', 'Total'],
  ['source', 'Source'], ['credits', 'Credits'], ['delivery', 'Delivery'], ['accounting', 'Accounting'],
] as const
type RegisterSort = typeof registerColumns[number][0]

function Register({ base, master, type, options, report }: { base: string; master: string; type: DocumentType; options: DocumentOptions; report: boolean }) {
  const [filters, setFilters] = useState({ q: '', number: '', customer: '', branch: '', from: '', through: '', source: '', charged: '', delivery: '', accounting: '', regulator: '' })
  const [page, setPage] = useState(1)
  const [sort, setSort] = useState<{ key: RegisterSort; descending: boolean }>({ key: 'date', descending: true })
  const params = new URLSearchParams(Object.entries(filters).filter(([, value]) => value !== ''))
  params.set('sort', sort.key)
  params.set('direction', sort.descending ? 'desc' : 'asc')
  params.set('page', String(page))
  const path = base + '/' + type + '/register?' + params
  const query = useQuery({ queryKey: [...queryRoot(base), 'register', type, params.toString()], queryFn: () => api<DocumentRegisterData>(path), retry: false })
  const change = (key: keyof typeof filters, value: string) => { setPage(1); setFilters(previous => ({ ...previous, [key]: value })) }
  const order = (key: RegisterSort) => {
    setPage(1)
    setSort(previous => ({ key, descending: previous.key === key ? !previous.descending : key === 'date' }))
  }
  const text = (key: keyof typeof filters, title: string, type = 'text') => <Field id={'register-' + key} label={title}>
    <Input id={'register-' + key} value={filters[key]} type={type} maxLength={120} onChange={e => change(key, e.target.value)} /></Field>
  const select = (key: keyof typeof filters, title: string, choices: string[]) => <Field id={'register-' + key} label={title}>
    <Select id={'register-' + key} value={filters[key]} onChange={e => change(key, e.target.value)}>
      <option value="">All</option>{choices.map(value => <option value={value} key={value}>{statusName(value)}</option>)}
    </Select></Field>
  return <Card className="workspace-card doc-panel doc-register">
    <div className="doc-toolbar">
      <div><h2>{documentLabels[type]} register</h2>{query.data && <p className="doc-note">{query.data.total} committed</p>}</div>
      <div className="doc-actions">
        {options.canWrite && <Button asChild><Link to={documentsRoot + '/' + type + '/new'}>
          <Plus size={16} aria-hidden="true" /> Add {documentLabels[type]}
        </Link></Button>}
        {options.canExport && <Button asChild variant="light">
          <a href={'/api' + path + '&export=true&format=xlsx'} download>Export Excel</a>
        </Button>}
      </div>
    </div>
    <div className="doc-grid doc-register-filters">
      {text('q', 'Search by document or customer', 'search')}
      <Field id="register-branch" label="Branch"><Select id="register-branch" value={filters.branch} onChange={e => change('branch', e.target.value)}>
        <option value="">All branches</option>{options.branches.map(x => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}</Select></Field>
      {text('from', 'From date', 'date')}{text('through', 'Through date', 'date')}
    </div>
    <details><summary>More filters</summary><div className="doc-grid">
      {text('number', 'Document number')}
      <Reference id="register-customer" label="Customer" kind="customers" base={master} value={filters.customer}
        emptyLabel="All customers" onChange={value => change('customer', value)} />
      {text('source', 'Source reference')}
      {type !== 'SalesOrder' && select('delivery', 'Electronic delivery', ['PendingPdf', 'Queued', 'Sending', 'AcceptedByProvider', 'Failed', 'RetryScheduled', 'RequiresReview', 'Delivered', 'Bounced'])}
      {select('accounting', 'Accounting synchronization', ['AwaitingConnection', 'NotConfigured'])}
      {type !== 'SalesOrder' && select('regulator', 'BIR reporting', ['AuthorizationRequired', 'NotApplicable'])}
      {type !== 'SalesOrder' && <Field id="register-charged" label="Credit consumption"><Select id="register-charged" value={filters.charged} onChange={e => change('charged', e.target.value)}>
        <option value="">All</option><option value="true">One credit</option><option value="false">Zero credits</option>
      </Select></Field>}
    </div></details>
    <div className="doc-mobile-sort">
      <Field id="register-sort" label="Sort by"><Select id="register-sort" value={sort.key} onChange={event => order(event.target.value as RegisterSort)}>
        {registerColumns.map(([key, title]) => <option key={key} value={key}>{title}</option>)}
      </Select></Field>
      <Button type="button" variant="light" onClick={() => order(sort.key)}>
        {sort.descending ? <ArrowDown size={16} aria-hidden="true" /> : <ArrowUp size={16} aria-hidden="true" />}
        {sort.descending ? 'Descending' : 'Ascending'}
      </Button>
    </div>
    {query.isPending ? <LoadingState /> : query.isError ? <ErrorState>{errorMessage(query.error)}</ErrorState> :
      query.data.items.length ? <><div className="doc-table doc-register-table" role="region" aria-label={documentLabels[type] + ' records'} tabIndex={0}>
        <Table className="transaction-register" aria-label={documentLabels[type] + ' transactions'}>
          <thead><tr>{registerColumns.map(([key, title]) => <th scope="col" key={key}
            aria-sort={sort.key === key ? sort.descending ? 'descending' : 'ascending' : undefined}>
            <button className="register-sort" type="button" onClick={() => order(key)}>{title}
              {sort.key === key && (sort.descending ? <ArrowDown size={14} aria-hidden="true" /> : <ArrowUp size={14} aria-hidden="true" />)}
            </button>
          </th>)}</tr></thead>
          <tbody>{query.data.items.map(row => <tr key={row.document.id} className="document-drilldown">
            <td><DocumentLink doc={row.document} readOnly={report} /></td><td>{row.document.date}</td>
            <td>{row.document.customerName}</td><td>{row.document.currency} {transactionNumber(row.document.total)}</td><td>{row.sourceNumber || '—'}</td>
            <td>{row.document.credits}</td><td>{statusName(row.electronicDelivery)}</td><td>{statusName(row.accounting)}</td></tr>)}</tbody>
        </Table>
      </div>
        <ul className="doc-mobile-records" aria-label={documentLabels[type] + ' records'}>
          {query.data.items.map(({ document: doc, sourceNumber, electronicDelivery, accounting }) => <li key={doc.id}>
            <Link className="doc-mobile-record" to={documentPath(doc.type, doc.id, report)}>
              <span className="doc-mobile-record-body"><strong>{doc.number}</strong><span>{doc.customerName}</span>
                <small>{doc.date}{sourceNumber ? ' · ' + sourceNumber : ''}</small></span>
              <span className="doc-mobile-record-meta"><strong>{doc.currency} {transactionNumber(doc.total)}</strong>
                <small>{statusName(type === 'SalesOrder' ? accounting : electronicDelivery)}</small></span>
              <ChevronRight size={17} aria-hidden="true" />
            </Link>
          </li>)}
        </ul>
      </> : <p>No committed documents match these filters.</p>}
    {query.data && <Pages page={page} total={query.data.total} size={query.data.pageSize} change={setPage} />}
  </Card>
}

export function DocumentLink({ doc, readOnly = false }: { doc: Pick<DocumentReceipt, 'id' | 'type' | 'number'>; readOnly?: boolean }) {
  return <Link className="text-link" to={documentPath(doc.type, doc.id, readOnly)}>{doc.number}</Link>
}

export function Pages({ page, total, size, change }: { page: number; total: number; size: number; change: (page: number) => void }) {
  if (total <= size && page === 1) return null
  return <div className="doc-actions">
    <Button variant="light" disabled={page === 1} onClick={() => change(page - 1)}>Previous</Button>
    <span>Page {page} of {Math.max(1, Math.ceil(total / size))}</span>
    <Button variant="light" disabled={page * size >= total} onClick={() => change(page + 1)}>Next</Button>
  </div>
}

type Series = { id: string; type: DocumentType; branchId: string | null; effectiveFrom: string; prefix: string; digits: number; revision: number; nextNumber: number; initialNumber: number }
type SeriesList = { series: Series[]; branches: Choice[]; registeredName?: string }
const seriesPrefixes = { SalesInvoice: 'SI-', CreditMemo: 'CM-', SalesOrder: 'SO-' }
const formatSequence = (prefix: string, digits: number, number: number) => prefix + String(number).padStart(digits, '0')

export function Numbering({ base, initialType, initialBranch, initialDate, canPublish = false }: {
  base: string; initialType?: DocumentType; initialBranch: string; initialDate: string; canPublish?: boolean
}) {
  const client = useQueryClient()
  const [type, setType] = useState<DocumentType>(initialType ?? 'SalesInvoice')
  const [selectedBranch, setBranch] = useState(initialBranch)
  const [message, setMessage] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const query = useQuery({ queryKey: [...queryRoot(base), 'numbering'], queryFn: () => api<SeriesList>(base + '/numbering'), retry: false })
  if (query.isPending) return <LoadingState label="Loading numbering revisions…" />
  if (query.isError) return <ErrorState>{errorMessage(query.error)}</ErrorState>
  const branchChoice = query.data.branches.find(item => item.id === selectedBranch)
  const branch = branchChoice?.id ?? ''
  const latest = query.data.series.find(x => x.type === type && (x.branchId ?? '') === branch)
  const suggestedPrefix = (branchChoice ? branchChoice.code + '-' : '') + seriesPrefixes[type]
  const date = /^\d{4}-\d{2}-\d{2}$/.test(initialDate) ? initialDate : manilaDate()
  const effective = query.data.series.find(x => x.type === type && (x.branchId ?? '') === branch && x.effectiveFrom <= date) ??
    query.data.series.find(x => x.type === type && !x.branchId && x.effectiveFrom <= date)
  const effectiveFrom = latest && latest.effectiveFrom > date ? latest.effectiveFrom : date
  const sequence = latest ? Math.max(latest.nextNumber, ...query.data.series
    .filter(row => row.type === type && row.prefix === latest.prefix).map(row => row.nextNumber)) : 1
  const save = async (fields: FormData) => {
    setBusy(true); setError(''); setMessage('')
    try {
      await api(base + '/numbering/' + type, 'POST', { branchId: branch || null, effectiveFrom: fields.get('effective'),
        prefix: fields.get('prefix'), digits: Number(fields.get('digits')), initialNumber: Number(fields.get('number')), expectedRevision: latest?.revision ?? 0 })
      await client.invalidateQueries({ queryKey: queryRoot(base) })
      setMessage('Numbering revision published.')
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }
  return <Card className="workspace-card doc-panel">
    <h2>Automatic document numbering</h2>
    {query.data.registeredName && <p>{query.data.registeredName}</p>}
    <p>{canPublish ? 'Publish an approved sequence for each document type.' : 'EMBM vendor administrators manage these series.'}
      {' '}eFiscal assigns the number when you save a Sales Order or confirm Save &amp; Send.</p>
    <form className="doc-form" onSubmit={e => { e.preventDefault(); if (canPublish) void save(new FormData(e.currentTarget)) }}>
      <fieldset className="doc-grid" disabled={busy}>
        <Field id="series-type" label="Document type"><Select id="series-type" value={type} onChange={e => setType(e.target.value as DocumentType)}>
          {documentTypes.map(x => <option key={x} value={x}>{documentLabels[x]}</option>)}</Select></Field>
        <Field id="series-branch" label="Branch scope"><Select id="series-branch" value={branch} onChange={e => setBranch(e.target.value)}>
          <option value="">Company-wide</option>{query.data.branches.map(x => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}</Select></Field>
        {canPublish ? <SeriesFields key={type + ':' + branch + ':' + (latest?.revision ?? 0)} prefix={latest?.prefix ?? suggestedPrefix}
          digits={latest?.digits ?? 6} number={sequence} effectiveFrom={effectiveFrom} /> :
          <p>{effective ? <>Effective {effective.effectiveFrom} · Next on this revision{' '}
            <strong>{effective.nextNumber >= 10 ** effective.digits ? 'Exhausted' :
              formatSequence(effective.prefix, effective.digits, effective.nextNumber)}</strong></> : 'No series is effective for the selected date.'}</p>}
      </fieldset>
      {canPublish && <p className="doc-note">An effective branch sequence takes priority over the company-wide sequence.</p>}
      {error && <ErrorState>{error}</ErrorState>}
      {message && <p role="status">{message}</p>}
      {canPublish && <div><Button type="submit" disabled={busy}>Publish numbering revision</Button></div>}
    </form>
    <h3>Numbering history</h3>
    <div className="doc-table" role="region" aria-label="Series revisions" tabIndex={0}><Table>
      <thead><tr>{['Type', 'Scope', 'Prefix', 'Revision', 'Effective', 'Next sequence on revision'].map(x => <th scope="col" key={x}>{x}</th>)}</tr></thead>
      <tbody>{query.data.series.map(row => <tr key={row.id}><td>{documentLabels[row.type]}</td>
        <td>{query.data.branches.find(x => x.id === row.branchId)?.code ?? 'Company-wide'}</td><td>{row.prefix}</td>
        <td>{row.revision}</td><td>{row.effectiveFrom}</td><td>{row.nextNumber >= 10 ** row.digits ? 'Exhausted' : formatSequence(row.prefix, row.digits, row.nextNumber)}</td></tr>)}</tbody>
    </Table></div>
  </Card>
}

function SeriesFields({ prefix, digits, number, effectiveFrom }: { prefix: string; digits: number; number: number; effectiveFrom: string }) {
  const [prefixInput, setPrefix] = useState(prefix)
  const [lengthInput, setLength] = useState(String(digits))
  const [sequence, setNumber] = useState(number)
  const length = Number(lengthInput)
  const maximum = length >= 3 && length <= 12 && Number.isInteger(length) ? 10 ** length - 1 : 0
  const normalized = prefixInput.trim().toUpperCase()
  const example = /^[A-Z0-9/-]{1,24}$/.test(normalized) && Number.isInteger(sequence) && sequence > 0 && sequence <= maximum
    ? formatSequence(normalized, length, sequence) : '—'
  return <>
    <Field id="series-prefix" label="Prefix"><Input id="series-prefix" name="prefix" required maxLength={24}
      value={prefixInput} onChange={event => setPrefix(event.target.value)} /></Field>
    <Field id="series-length" label="Number length"><Input id="series-length" name="digits" type="number" min="3" max="12"
      value={lengthInput} onChange={event => setLength(event.target.value)} required /></Field>
    <Field id="series-number" label="Starting sequence"><SerialInput id="series-number" name="number"
      initial={number} digits={length} change={setNumber} /></Field>
    <Field id="series-effective" label="Effective from"><Input id="series-effective" name="effective" type="date" defaultValue={effectiveFrom} required /></Field>
    <div className="doc-series-example"><label htmlFor="series-example">Example document number</label>
      <output id="series-example" htmlFor="series-prefix series-length series-number" className="doc-amount">{example}</output></div>
  </>
}

type HistoryPage = { page: number; pageSize: number; total: number; items: { document: Pick<DocumentReceipt, 'id' | 'type' | 'number'>; attempt: DeliveryAttempt }[] }
function DeliveryHistory({ base }: { base: string }) {
  const [page, setPage] = useState(1)
  const query = useQuery({ queryKey: [...queryRoot(base), 'delivery', page],
    queryFn: () => api<HistoryPage>(base + '/delivery-history?page=' + page), refetchInterval: 5000, retry: false })
  return <Card className="workspace-card doc-panel"><h2>Email delivery history</h2>
    {query.isPending ? <LoadingState /> : query.isError ? <ErrorState>{errorMessage(query.error)}</ErrorState> :
      query.data.items.length ? <>
        <div className="doc-table" role="region" aria-label="Delivery attempt history" tabIndex={0}><Table>
          <thead><tr>{['Document', 'Time', 'Recipient', 'Attempt', 'Status', 'Reference'].map(x => <th scope="col" key={x}>{x}</th>)}</tr></thead>
          <tbody>{query.data.items.map(({ document, attempt }) => <tr key={attempt.id}><td><DocumentLink doc={document} /></td>
            <td>{manilaTimestamp.format(new Date(attempt.at))}</td><td>{attempt.recipient}</td><td>{attempt.attempt}</td>
            <td><Badge>{statusName(attempt.status)}</Badge></td><td>{attempt.providerReference ?? attempt.errorCategory ?? '—'}</td></tr>)}</tbody></Table></div>
        <Pages page={page} total={query.data.total} size={query.data.pageSize} change={setPage} />
      </> : <p>No delivery attempts have been recorded in this company.</p>}
  </Card>
}

