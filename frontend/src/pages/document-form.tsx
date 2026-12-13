import { lazy, Suspense, useEffect, useRef, useState, type FormEvent } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { ArrowLeft, Calculator, Check, ClipboardList, FileMinus2, Plus, ReceiptText, Send } from 'lucide-react'
import { Badge, Button, Card, Dialog, DialogContent, ErrorState, Field, Input, LoadingState, Money, Select } from '@/components/ui'
import { api, apiBlob, ApiError, errorMessage, manilaDate } from '@/lib/account-api'
import { asText, masterRoot, type MasterDetail, type MasterFields, type MasterMenu } from '@/lib/master-data'
import {
  decimalEntry, documentLabels, documentsRoot, procedureName, transactionNumber, type DocumentOptions, type DocumentPreview, type DocumentReceipt,
  type DocumentType, type EmailPreview, type ExternalSource, type SourceDocument,
} from '@/lib/document-api'
import { Reference } from './master-fields'
import { SearchDropdown } from '@/components/search-dropdown'
import { TemplateVariableEditor } from '@/components/template-variable-editor'
import { blankLine, DiscountSelections, DocumentCustomFields, DocumentLineFields, type LineDraft } from './document-line-fields'
import { DocumentLineImport } from './document-line-import'
import { CalculationDetails, DocumentTotals, LineTable } from './document-viewer'
import { emptyCwt, emptyStatutoryIdentity, InvoiceFiscalFields } from './invoice-fiscal-fields'

const optional = (value: string) => value.trim() || null
const DocumentPdfPreview = lazy(() => import('./document-pdf-preview'))
const leaveWarning = 'Leave this form? Uncommitted document inputs will be lost.'
export const mayChangeDocumentContext = () => window.dispatchEvent(new Event('efiscal-document-context', { cancelable: true }))
const emptyHeader = { remarks: '', adjustmentReason: '', adjustmentKind: 'Return', requestedDeliveryDate: '', shippingAddress: '',
  salesperson: '', purchaseOrderReference: '', externalReference: '', warehouseReference: '' }

export function DocumentForm({ base, master, type, options, branch, canManageCompany, source, externalKey, historicalReference, onCommitted }: {
  base: string; master: string; type: DocumentType; options: DocumentOptions; branch?: string; source: string; externalKey: string; historicalReference: string
  canManageCompany: boolean
  onCommitted: (result: DocumentReceipt) => void
}) {
  const order = type === 'SalesOrder'
  const credit = type === 'CreditMemo'
  const sourceType = credit ? 'SalesInvoice' : 'SalesOrder'
  const path = base + '/' + type
  const client = useQueryClient()
  const historical = credit && options.development ? historicalReference : ''
  const incoming = type === 'SalesInvoice' && options.development ? externalKey : historical
  const [sourcing, setSourcing] = useState(incoming ? 'external' : credit || source ? 'internal' : 'direct')
  const [sourceId, setSourceId] = useState(source)
  const [sourceSearch, setSourceSearch] = useState('')
  const [cwt, setCwt] = useState(emptyCwt)
  const [statutoryIdentity, setStatutoryIdentity] = useState(emptyStatutoryIdentity)
  const [date, setDate] = useState(manilaDate)
  const [branchId, setBranchId] = useState(branch ?? options.branches[0]?.id ?? '')
  const numberingPath = documentsRoot + '/numbering?' + new URLSearchParams({ type, branch: branchId, date })
  const [customerId, setCustomerId] = useState('')
  const [currency, setCurrency] = useState('')
  const [priceListId, setPriceListId] = useState('')
  const [paymentTermId, setPaymentTermId] = useState('')
  const [salePayment, setSalePayment] = useState('')
  const [allowPartial, setAllowPartial] = useState(false)
  const [header, setHeader] = useState(emptyHeader)
  const [custom, setCustom] = useState<MasterFields>({})
  const [lines, setLines] = useState<LineDraft[]>(credit || source || incoming ? [] : [blankLine(1)])
  const [discounts, setDiscounts] = useState<string[]>([])
  const [emailTemplate, setEmailTemplate] = useState('')
  const [personalizing, setPersonalizing] = useState(false)
  const [emailBody, setEmailBody] = useState<string | null>(null)
  const [recipient, setRecipient] = useState('')
  const [review, setReview] = useState<DocumentPreview>()
  const [authorizedRecipients, setAuthorizedRecipients] = useState<string[]>([])
  const [email, setEmail] = useState<EmailPreview>()
  const [pdf, setPdf] = useState('')
  const [confirm, setConfirm] = useState(false)
  const [dirty, setDirty] = useState(false)
  const [busy, setBusy] = useState('')
  const [error, setError] = useState('')
  const [uncertain, setUncertain] = useState(false)
  const operation = useRef('')
  const nextLine = useRef(2)
  const menu = useQuery({ queryKey: ['master-data', master, 'menu'], queryFn: () => api<MasterMenu>(master), retry: false })
  const datedCwt = date !== manilaDate()
  const cwtOptions = useQuery({ queryKey: ['invoice-cwt-options', path, date], enabled: type === 'SalesInvoice' && datedCwt && !!date,
    queryFn: () => api<DocumentOptions>(path + '/options?' + new URLSearchParams({ date })), retry: false })
  const cwtChoices = datedCwt ? cwtOptions.data?.cwtChoices ?? options.cwtChoices.filter(choice => !choice.company) : options.cwtChoices
  const message = useQuery({ queryKey: ['document-email-message', path, emailTemplate], enabled: !order && personalizing,
    queryFn: () => api<{ body: string; variables: string[] }>(path + '/email-message' + (emailTemplate ? '?template=' + emailTemplate : '')),
    retry: false })
  const linked = useQuery({ queryKey: ['fiscal-documents', base, 'source', sourceType, sourceId],
    queryFn: () => api<SourceDocument>(base + '/' + sourceType + '/' + sourceId + '/source-lines'), enabled: sourcing === 'internal' && !!sourceId, retry: false })
  const selectedCustomer = customerId || linked.data?.document.customerId || ''
  const customer = useQuery({ queryKey: ['fiscal-documents', master, 'customer', selectedCustomer], retry: false,
    enabled: !!selectedCustomer && (menu.data?.definitions.some(definition => definition.key === 'customers') ?? false),
    queryFn: () => api<MasterDetail>(master + '/customers/' + selectedCustomer) })
  const customerFields = customer.data?.record.data
  const firstLine = lines[0]
  const replaceEmptyLine = lines.length === 1 && !firstLine.itemId && firstLine.quantity === '1.00' && !firstLine.unitPrice &&
    !firstLine.unitId && !firstLine.taxGroupId && !firstLine.description && firstLine.discountGroupIds === null &&
    !firstLine.accountId && !firstLine.projectId && !firstLine.departmentId && !firstLine.locationId && !firstLine.eligibility.category &&
    !Object.keys(firstLine.custom).length
  const openSources = !order && sourcing !== 'external' && !!selectedCustomer
  const sourceFilters = new URLSearchParams({ customer: selectedCustomer, q: sourceSearch,
    ...(date ? { on: date } : {}), ...(credit ? { adjustment: header.adjustmentKind } : {}) })
  const pick = useQuery({ queryKey: ['fiscal-documents', base, 'source-lookup', type, sourceFilters.toString()],
    queryFn: () => api<{ id: string; number: string; date: string }[]>(path + '/customer-sources?' + sourceFilters),
    enabled: openSources, retry: false })
  const sourceKey = incoming || 'sample-order'
  const external = useQuery({ queryKey: ['fiscal-documents', base, 'external-source', sourceKey],
    queryFn: () => api<ExternalSource>(base + (historical ? '/historical-credit/' : '/external-order/') + encodeURIComponent(sourceKey)), enabled: sourcing === 'external', retry: false })
  const seeded = useRef(false)
  useEffect(() => {
    const order = external.data
    if (!incoming || !order || seeded.current || sourcing !== 'external') return
    seeded.current = true
    if (order.branchId) setBranchId(order.branchId)
    const mapped = order.lines.filter(line => Number(line.remainingQuantity) > 0)
    setLines(mapped.map((line, index) => ({ ...blankLine(index + 1), itemId: line.itemId,
      unitId: line.unitId, quantity: decimalEntry(line.remainingQuantity), externalLineKey: line.key })))
    nextLine.current = mapped.length + 1
  }, [incoming, external.data, sourcing])
  const amountOnly = credit && header.adjustmentKind === 'PriceAdjustment'

  useEffect(() => {
    if (!dirty) return
    function pageLeave(event: BeforeUnloadEvent) { event.preventDefault(); event.returnValue = '' }
    function routeChange(event: Event) { if (!window.confirm(leaveWarning)) event.preventDefault() }
    function linkClick(event: MouseEvent) {
      const anchor = event.target instanceof Element ? event.target.closest('a[href]') : null
      if (!anchor || anchor.getAttribute('target') || anchor.hasAttribute('download') || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return
      const next = new URL(anchor.getAttribute('href')!, window.location.href)
      if (next.origin === window.location.origin && next.pathname !== window.location.pathname && !window.confirm(leaveWarning)) {
        event.preventDefault(); event.stopPropagation()
      }
    }
    window.addEventListener('beforeunload', pageLeave)
    window.addEventListener('efiscal-document-context', routeChange)
    document.addEventListener('click', linkClick, true)
    return () => {
      window.removeEventListener('beforeunload', pageLeave)
      window.removeEventListener('efiscal-document-context', routeChange)
      document.removeEventListener('click', linkClick, true)
    }
  }, [dirty])
  useEffect(() => () => { if (pdf) URL.revokeObjectURL(pdf) }, [pdf])

  function modify() {
    setDirty(true); setReview(undefined); setEmail(undefined); setPdf(''); setError('')
    operation.current = ''
  }
  function changeSource(value: string) {
    modify(); setSourcing(value); setSourceId(''); setCustomerId(selectedCustomer); setSourceSearch(''); setAuthorizedRecipients([]); setRecipient('')
    setCwt(emptyCwt); setStatutoryIdentity(emptyStatutoryIdentity)
    if (value === 'external' || sourcing === 'external') { setEmailBody(null); setPersonalizing(false) }
    setLines(value === 'direct' ? [blankLine(nextLine.current++)] : [])
  }
  function changeCustomer(value: string) {
    if (value === selectedCustomer) return
    modify(); setCustomerId(value); setSourceId(''); setSourceSearch(''); setRecipient(''); setAuthorizedRecipients([])
    setEmailBody(null); setPersonalizing(false)
    setCwt(emptyCwt); setStatutoryIdentity(emptyStatutoryIdentity)
    if (sourcing === 'internal') {
      setLines(credit ? [] : [blankLine(nextLine.current++)])
      if (!credit) setSourcing('direct')
    }
  }
  function selectSource(value: string) {
    if (value === sourceId) return
    modify(); setCustomerId(selectedCustomer); setSourceId(value); setRecipient(''); setAuthorizedRecipients([])
    setSourcing(value || credit ? 'internal' : 'direct')
    setLines(value || credit ? [] : [blankLine(nextLine.current++)])
  }
  function changeHeader(key: keyof typeof header, value: string) {
    modify(); setHeader(previous => ({ ...previous, [key]: value }))
  }
  function append(line: Partial<LineDraft> = {}, after?: number) {
    modify()
    const row = { ...blankLine(nextLine.current++), ...line }
    setLines(previous => {
      if (previous.length >= 100) return previous
      if (after === undefined) return [...previous, row]
      const position = previous.findIndex(item => item.key === after) + 1
      return [...previous.slice(0, position), row, ...previous.slice(position)]
    })
    if (sourcing === 'direct') requestAnimationFrame(() => document.getElementById('document-line-' + row.key + '-item')?.focus())
  }
  function input() {
    return {
      action: order ? 'CommitOnly' : 'CommitAndSend', date, branchId,
      customerId: sourcing === 'direct' ? optional(customerId) : linked.data?.document.customerId ?? external.data?.customerId ?? null,
      currency: optional(currency), priceListId: credit ? null : optional(priceListId), paymentTermId: credit || salePayment === 'Cash' ? null : optional(paymentTermId),
      salePayment: type === 'SalesInvoice' ? optional(salePayment) : null,
      sourceDocumentId: sourcing === 'internal' ? optional(sourceId) : null, externalOrderKey: sourcing === 'external' && !credit ? external.data?.key : null,
      historicalInvoiceReferenceId: sourcing === 'external' && credit ? external.data?.key : null,
      documentDiscountIds: !credit ? discounts : null, recipient: order ? null : optional(recipient),
      emailTemplateId: order ? null : optional(emailTemplate),
      emailBody: order ? null : emailBody,
      cwt: type === 'SalesInvoice' && cwt.choice ? cwt : null,
      statutoryIdentity: type === 'SalesInvoice' && statutoryIdentity.category ? statutoryIdentity : null,
      remarks: optional(header.remarks), adjustmentReason: credit ? optional(header.adjustmentReason) : null,
      adjustmentKind: credit ? header.adjustmentKind : null, requestedDeliveryDate: order ? optional(header.requestedDeliveryDate) : null,
      shippingAddress: order ? optional(header.shippingAddress) : null, salesperson: optional(header.salesperson),
      purchaseOrderReference: optional(header.purchaseOrderReference), externalReference: optional(header.externalReference),
      warehouseReference: order ? optional(header.warehouseReference) : null, allowPartial: order && allowPartial, custom,
      lines: lines.map(line => ({
        itemId: line.itemId || '00000000-0000-0000-0000-000000000000', unitId: optional(line.unitId),
        quantity: amountOnly ? null : optional(line.quantity), unitPrice: credit ? null : optional(line.unitPrice),
        taxGroupId: credit ? null : optional(line.taxGroupId), discountGroupIds: credit ? null : line.discountGroupIds,
        eligibility: !credit && line.eligibility.category ? { ...line.eligibility, quantity: optional(line.eligibility.quantity) } : null,
        sourceLineId: optional(line.sourceLineId), externalLineKey: optional(line.externalLineKey),
        adjustmentAmount: amountOnly ? optional(line.adjustmentAmount) : null, description: optional(line.description),
        projectId: optional(line.projectId), departmentId: optional(line.departmentId), locationId: optional(line.locationId),
        accountId: optional(line.accountId), custom: line.custom,
      })),
    }
  }
  async function preview(kind: 'totals' | 'pdf' | 'email') {
    setBusy(kind); setError('')
    try {
      if (kind === 'totals') {
        const result = await api<DocumentPreview>(path + '/preview', 'POST', input())
        setReview(result); setAuthorizedRecipients(result.recipients)
      } else if (kind === 'pdf') {
        const bytes = await apiBlob(path + '/pdf-preview', 'POST', input())
        setPdf(URL.createObjectURL(bytes))
      } else setEmail(await api<EmailPreview>(path + '/email-preview', 'POST', input()))
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy('') }
  }
  async function done(doc: DocumentReceipt) {
    setDirty(false); setUncertain(false); setConfirm(false)
    await Promise.all([client.invalidateQueries({ queryKey: ['fiscal-documents', base] }), client.invalidateQueries({ queryKey: ['commercial'] })])
    onCommitted(doc)
  }
  async function recover() {
    const result = await api<DocumentReceipt>(base + '/commit-result/' + operation.current)
    await done(result)
  }
  async function commit() {
    if (!review) return
    operation.current ||= crypto.randomUUID()
    setConfirm(false); setBusy('commit'); setError('')
    try {
      const result = await api<DocumentReceipt>(path + '/commit', 'POST', { key: operation.current, confirmation: review.confirmation, document: input() })
      await done(result)
    } catch (failure) {
      if (!(failure instanceof ApiError) || failure.status >= 500) {
        try { await recover() }
        catch { setUncertain(true); setError('Commitment status is uncertain. Check the result or retry with the same operation key.') }
      } else setError(errorMessage(failure))
    } finally { setBusy('') }
  }

  const canReview = lines.length > 0 && lines.every(line => !!line.itemId) && !!branchId && !!date &&
    (sourcing === 'direct' ? !!customerId : !!linked.data || !!external.data)
  const billingCharge = review ? review.billingChargePhp : options.billingChargePhp
  const missingCredits = !!review && (review.availableCredits ?? 0) < review.credits
  const ready = !!review && options.canCommit && review.seriesConfigured && !review.permitBlock && (order || review.senderConfigured && review.recipientReady && !missingCredits)
  const label = procedureName(type)
  const DocumentIcon = order ? ClipboardList : credit ? FileMinus2 : ReceiptText
  const SaveIcon = order ? Check : Send
  const submit = (event: FormEvent<HTMLFormElement>) => { event.preventDefault(); if (!review) void preview('totals') }
  const emailChoice =
    <Field id="doc-template-email" label="Email template">
      <Select id="doc-template-email" value={emailTemplate} onChange={e => { modify(); setEmailTemplate(e.target.value) }}>
        <option value="">Company default</option>{options.templates.filter(t => t.kind === 'email').map(x =>
          <option value={x.id} key={x.id}>{x.name} · v{x.currentVersion}{x.isDefault ? ' · Default' : ''}</option>)}</Select>
    </Field>

  return <div className="doc-stack doc-workstation">
    <Card className="workspace-card doc-panel doc-editor">
      <header className="doc-editor-header">
        <Link className="text-link doc-back" to={documentsRoot + '/' + type}><ArrowLeft size={15} aria-hidden="true" /> Back to register</Link>
        <div className="doc-toolbar">
          <div className="doc-editor-title"><span className="doc-document-icon"><DocumentIcon size={22} aria-hidden="true" /></span>
            <div><h1>New {documentLabels[type]}</h1><p className="doc-note">Number assigned on {order ? 'save' : 'posting'}</p></div>
          </div>
          {options.development && !order && <Badge tone="warning">Test delivery</Badge>}
        </div>
      </header>
      <form className="doc-form" onSubmit={submit} onInvalidCapture={event => {
        let section = (event.target as HTMLElement).closest('details')
        while (section) {
          section.open = true
          section = section.parentElement?.closest('details') ?? null
        }
      }}>
        <fieldset className="doc-layout doc-fieldset" disabled={!!busy || uncertain}>
          <div className="doc-stack doc-entry-fields">
            <div className="doc-context-grid">
              <section className="doc-entry-context" aria-labelledby="doc-customer-title">
                <h2 id="doc-customer-title">Customer information</h2>
                {sourcing !== 'external' && <Reference searchable base={master} id="doc-customer" label="Customer" kind="customers"
                  value={selectedCustomer} required onChange={changeCustomer} />}
                {sourcing === 'external' && <p className="doc-note">Uses the customer on the connected source document.</p>}
                {customerFields && <dl className="doc-customer-details">
                  <div><dt>Address</dt><dd>{asText(customerFields.registeredAddress) || asText(customerFields.billingAddress) || '—'}</dd></div>
                  <div><dt>Email</dt><dd>{asText(customerFields.email) || '—'}</dd></div>
                  <div><dt>Contact number</dt><dd>{asText(customerFields.mobile) || asText(customerFields.telephone) || '—'}</dd></div>
                </dl>}
                <Field id="doc-remarks" label="Remarks"><textarea id="doc-remarks" rows={2} maxLength={1000} value={header.remarks}
                  onChange={e => changeHeader('remarks', e.target.value)} /></Field>
                {sourcing === 'direct' && menu.data?.definitions.some(definition => definition.key === 'customers' && definition.canWrite) &&
                  <Link className="text-link" to={masterRoot + '/customers'} target="_blank" rel="noreferrer">Manage customers</Link>}
              </section>
              <section className="doc-entry-context" aria-labelledby="doc-details-title">
                <h2 id="doc-details-title">{documentLabels[type]} information</h2>
                <div className="doc-grid doc-header-fields">
                <Field id="doc-date" label="Document date"><Input id="doc-date" type="date" value={date}
                  onChange={e => {
                    modify()
                    setDate(e.target.value)
                    if (cwtChoices.some(choice => choice.company && choice.id === cwt.choice)) setCwt(emptyCwt)
                  }} required /></Field>
                <Field id="doc-branch" label="Document branch"><Select id="doc-branch" value={branchId} required onChange={e => { modify(); setBranchId(e.target.value) }}>
                  <option value="">Select branch</option>{options.branches.map(x => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}</Select></Field>
                {!order && !credit && options.development && <Field id="doc-source-mode" label="Invoice source"><Select id="doc-source-mode" value={sourcing} onChange={e => changeSource(e.target.value)}>
                  <option value="direct">Direct entry</option><option value="internal">From a Sales Order</option>
                  {options.development && <option value="external">{incoming ? 'Connected source order' : 'External Sales Order (test)'}</option>}</Select></Field>}
                {credit && <Field id="adjustment-kind" label="Adjustment type"><Select id="adjustment-kind" value={header.adjustmentKind}
                  onChange={e => changeHeader('adjustmentKind', e.target.value)}><option value="Return">Quantity return</option>
                  <option value="PriceAdjustment">Price adjustment amount</option></Select></Field>}
                {!credit && <Field id="doc-currency" label="Currency code"><Input id="doc-currency" maxLength={3} placeholder="Customer default or PHP" value={currency}
                  onChange={e => { modify(); setCurrency(e.target.value) }} /></Field>}
                {review && <dl className="doc-customer-details"><div><dt>Exchange rate</dt><dd>{transactionNumber(review.exchangeRate)}</dd></div></dl>}
                <Field id="doc-externalReference" label="External reference"><Input id="doc-externalReference" value={header.externalReference} maxLength={120}
                  onChange={e => changeHeader('externalReference', e.target.value)} /></Field>
                </div>
                {credit && <Field id="doc-reason" label="Adjustment reason"><Input id="doc-reason" value={header.adjustmentReason} required maxLength={500}
                  onChange={e => changeHeader('adjustmentReason', e.target.value)} /></Field>}
              </section>
            </div>
            {(openSources || sourcing !== 'direct') && <section className="doc-entry-context" aria-labelledby="doc-source-title">
              <h2 id="doc-source-title">{credit ? 'Original invoice' : 'Sales Order source'}</h2>
              {(openSources || sourcing === 'internal' && !!sourceId) && <div className="doc-stack">
                {openSources && <div className="doc-grid">
                  <Field id="doc-source" label={credit ? 'Original Sales Invoice' : 'Committed Sales Order'}>
                    <div className="record-select"><Select id="doc-source" value={sourceId} required={credit || sourcing === 'internal'}
                      onChange={e => selectSource(e.target.value)}>
                      <option value="">{pick.isFetching ? 'Loading customer documents…' : pick.data?.length === 0
                        ? 'No matching documents for this customer' : credit ? 'Select the original invoice' : 'Select a Sales Order (optional)'}</option>
                      {linked.data && !pick.data?.some(item => item.id === sourceId) &&
                        <option value={sourceId}>{linked.data.document.number} · {linked.data.document.date}</option>}
                      {pick.data?.map(document => <option key={document.id} value={document.id}>{document.number} · {document.date}</option>)}
                    </Select><SearchDropdown id="doc-source" label={documentLabels[sourceType]} loading={pick.isFetching} onSearch={setSourceSearch}
                      options={pick.data?.map(document => ({ value: document.id, label: document.number + ' · ' + document.date })) ?? []}
                      choose={selectSource} /></div>
                  </Field>
                </div>}
                {(pick.isError || linked.isError) && <ErrorState>{errorMessage(pick.error ?? linked.error)}</ErrorState>}
                {linked.data && <>
                  <p><Link className="text-link" to={documentsRoot + '/' + sourceType + '/' + sourceId} target="_blank" rel="noreferrer">
                    {linked.data.document.number}</Link> · {linked.data.document.date} · {linked.data.document.customerName} · {linked.data.document.currency}</p>
                  <ul className="doc-source-lines">{linked.data.lines.map(line => <li key={line.id}>
                    <div><strong>{line.itemCode}</strong> · {line.description}
                      <small>{transactionNumber(line.remainingQuantity)} {line.unitCode} remaining{credit && ' · ' + linked.data.document.currency + ' ' + transactionNumber(line.remainingAmount) + ' creditable'}</small>
                    </div>
                    <Button type="button" variant="light"
                      disabled={lines.some(row => row.sourceLineId === line.id) || (credit && amountOnly ? Number(line.remainingAmount) <= 0 : Number(line.remainingQuantity) <= 0)}
                      onClick={() => append({
                        itemId: line.itemId, unitId: line.unitId, sourceLineId: line.id, quantity: decimalEntry(line.remainingQuantity),
                        ...(credit ? {} : { description: line.description, unitPrice: decimalEntry(line.unitPrice), taxGroupId: line.taxGroupId ?? '',
                          discountGroupIds: line.lineDiscountIds ?? null }),
                      })}>Add {line.itemCode} from source</Button>
                  </li>)}</ul>
                </>}
              </div>}
              {sourcing === 'external' && (external.isError ? <ErrorState>{errorMessage(external.error)}</ErrorState> : external.data && <div className="doc-stack">
                <p>{external.data.number} · {external.data.connector}</p>{historical && external.data.lines.map(line => <p key={line.key}>Remaining eligible quantity {transactionNumber(line.remainingQuantity)} · PHP {transactionNumber(line.remainingAmount)}</p>)}{external.data.financialReview && <ErrorState>{external.data.financialReview}</ErrorState>}
                {external.data.marketplace && <p>Invoice total PHP {transactionNumber(external.data.marketplace.invoiceTotal)} · Marketplace settlement PHP {transactionNumber(external.data.marketplace.settlement)}</p>}
                <div className="doc-actions">{external.data.lines.map(line =>
                  <Button type="button" variant="light" key={line.key} disabled={Number(line.remainingQuantity) <= 0 || lines.some(row => row.externalLineKey === line.key)}
                    onClick={() => append({ itemId: line.itemId, unitId: line.unitId, quantity: decimalEntry(line.remainingQuantity), externalLineKey: line.key })}>{incoming ? 'Add connected source line' : 'Add external fixture line'}</Button>)}</div></div>)}
            </section>}
            <section className="doc-entry" aria-labelledby="doc-entry-title">
              <div className="doc-entry-header">
                <h2 id="doc-entry-title">{credit ? 'Lines to credit' : 'Line items'}</h2>
                <div className="doc-actions">
                  {sourcing === 'direct' && menu.data?.definitions.some(definition => definition.key === 'items' && definition.canWrite) &&
                    <Link className="text-link" to={masterRoot + '/items'} target="_blank" rel="noreferrer">Manage items</Link>}
                  <span className="doc-note">{lines.length} {lines.length === 1 ? 'line' : 'lines'}</span>
                </div>
              </div>
              <div className={credit ? 'doc-line-grid doc-credit-line doc-column-headings' : 'doc-line-grid doc-column-headings'} aria-hidden="true">
                <span>#</span><span>Item or service</span><span>{amountOnly ? 'Credit amount' : 'Qty'}</span>
                {!credit && <><span>UOM</span><span>Unit price</span><span>Discount</span><span>Tax group</span></>}
                <span>Amount{review ? ' (' + review.currency + ')' : ''}</span><span />
              </div>
              {lines.map((line, index) => <DocumentLineFields key={line.key} line={line} index={index} calculated={review?.lines.find(result => result.position === index + 1)} type={type} master={master} menu={menu.data}
                linked={sourcing === 'internal'} insert={sourcing === 'direct' && lines.length < 100 ? () => append({}, line.key) : undefined} source={linked.data?.lines.find(x => x.id === line.sourceLineId)} amountOnly={amountOnly}
                change={value => { modify(); setLines(current => current.map(item => item.key === line.key ? { ...item, ...value } : item)) }}
                remove={lines.length > 1 || sourcing !== 'direct' ? () => { modify(); setLines(previous => previous.filter(x => x.key !== line.key)) } : undefined} />)}
              {!lines.length && <p className="doc-entry-empty">Select a source document and add the lines to include.</p>}
              {sourcing === 'direct' && <div className="doc-entry-footer">
                <Button type="button" variant="light" disabled={lines.length >= 100} onClick={() => append()}><Plus size={15} aria-hidden="true" /> Add line</Button>
                <DocumentLineImport path={path} available={100 - lines.length + Number(replaceEmptyLine)} append={rows => {
                  modify()
                  const imported = rows.map(row => ({ ...blankLine(nextLine.current++), ...row }))
                  setLines(previous => replaceEmptyLine ? imported : [...previous, ...imported])
                }} />
              </div>}
            </section>
          </div>
          <section className="doc-stack doc-entry-settings" aria-labelledby="doc-settings-title">
            <h2 id="doc-settings-title">Additional details</h2>
            {type === 'SalesInvoice' && <fieldset className="doc-payment">
              <legend>Invoice payment method</legend>
              {([['', 'Use customer terms'], ['Cash', 'Cash sales'], ['Charge', 'Charge sales']] as const).map(([value, title]) =>
                <label key={title} className="doc-check">
                  <input type="radio" name="salePayment" checked={salePayment === value} onChange={() => {
                    modify()
                    setSalePayment(value)
                    if (value === 'Cash') setPaymentTermId('')
                  }} />{title}
                </label>)}
            </fieldset>}
            {type === 'SalesInvoice' && <InvoiceFiscalFields choices={cwtChoices} cwt={cwt}
              changeCwt={value => { modify(); setCwt(value) }} identity={statutoryIdentity}
              changeIdentity={value => { modify(); setStatutoryIdentity(value) }} />}
            <nav aria-label="Fiscal setup" className="doc-fiscal-links">
              {[
                ['tax-groups', 'Tax groups'], ['discount-groups', 'Discount groups'], ['withholding-reference', 'Withholding tax'],
              ].filter(([section]) => menu.data?.definitions.some(definition => definition.key === (section === 'withholding-reference' ? 'tax-groups' : section)))
                .map(([section, title]) => <Link className="text-link" key={section} to={masterRoot + '/' + section}
                  target="_blank" rel="noreferrer">{title}</Link>)}
              {canManageCompany && <Link className="text-link" to={numberingPath} target="_blank" rel="noreferrer">Document numbering</Link>}
            </nav>
            <details className="doc-option"><summary>Terms, references and notes</summary><div className="doc-grid">
              {!credit && <>
                <Reference searchable base={master} id="doc-price-list" label="Price list" kind="price-lists" value={priceListId}
                  onChange={value => { modify(); setPriceListId(value) }} emptyLabel="Company defaults" />
                {salePayment !== 'Cash' && <Reference searchable base={master} id="doc-payment-term" label="Payment terms" kind="payment-terms" value={paymentTermId}
                  onChange={value => { modify(); setPaymentTermId(value) }} emptyLabel="Customer defaults" />}
              </>}
              {(['salesperson', 'purchaseOrderReference'] as const).map((key, index) =>
                <Field key={key} id={'doc-' + key} label={['Salesperson', 'Purchase order reference'][index]}>
                  <Input id={'doc-' + key} value={header[key]} maxLength={120} onChange={e => changeHeader(key, e.target.value)} /></Field>)}
              {order && <>
                <Field id="doc-requested-date" label="Requested delivery date"><Input id="doc-requested-date" type="date" value={header.requestedDeliveryDate}
                  onChange={e => changeHeader('requestedDeliveryDate', e.target.value)} /></Field>
                <Field id="doc-ship" label="Shipping address"><textarea id="doc-ship" rows={2} maxLength={600} value={header.shippingAddress}
                  onChange={e => changeHeader('shippingAddress', e.target.value)} /></Field>
                <Field id="doc-warehouse" label="Warehouse reference"><Input id="doc-warehouse" value={header.warehouseReference} maxLength={100}
                  onChange={e => changeHeader('warehouseReference', e.target.value)} /></Field>
              </>}
            </div>
            {order && <label className="doc-check"><input type="checkbox" checked={allowPartial} onChange={e => { modify(); setAllowPartial(e.target.checked) }} />
              Allow partial invoicing</label>}
            </details>
            <DocumentCustomFields id="doc-custom" type={type} line={false} values={custom} change={value => { modify(); setCustom(value) }} master={master} menu={menu.data} />
            {!credit && <details className="doc-option"><summary>Document discounts</summary>
              <DiscountSelections id="doc-document-discounts" label="Document discount" base={master} values={discounts}
                change={values => { modify(); setDiscounts(values) }} />
            </details>}
            {!order && <details className="doc-option"><summary>Delivery options</summary>
              <div className="doc-grid">{emailChoice}
                <Field id="doc-recipient" label="Authorized recipient"><Select id="doc-recipient" value={recipient}
                  onChange={e => { modify(); setRecipient(e.target.value) }}><option value="">Use customer default</option>
                  {authorizedRecipients.map(address => <option key={address} value={address}>{address}</option>)}</Select></Field>
              </div>
              <div className="doc-actions">
                <Button type="button" variant="light" onClick={() => {
                  if (personalizing) { if (emailBody !== null) modify(); setEmailBody(null) }
                  setPersonalizing(!personalizing)
                }}>{personalizing ? 'Use template message' : 'Personalize email message'}</Button>
              </div>
              {personalizing && (message.isPending ? <p role="status">Loading template message…</p> :
                message.isError ? <ErrorState>{errorMessage(message.error)}</ErrorState> :
                  <TemplateVariableEditor variables={message.data.variables} fields={[{
                    id: 'doc-email-body', label: 'Email message for this transaction', rows: 6, limit: 6000,
                    value: emailBody ?? message.data.body, change: value => { modify(); setEmailBody(value) },
                  }]} />)}
            </details>}
          </section>
          <aside className="doc-review" aria-labelledby="doc-review-title">
            <h2 id="doc-review-title">Transaction totals</h2>
            {!review && <dl className="doc-unquoted-total"><div><dt>{order ? 'Order total' : 'Net amount due'}</dt><dd>—</dd></div></dl>}
            {error && <ErrorState>{error}</ErrorState>}
            {!options.canCommit && <p className="doc-warning">Production issuance requires verified authorizations. Preview is available.</p>}
            {review && <div className="doc-stack">
              <h3>Calculated document totals</h3><p>{review.customerName} · {review.currency} · Due {review.dueDate} · Rate {transactionNumber(review.exchangeRate)}</p>
              {review.salePayment && <p>Payment method · {review.salePayment === 'Cash' ? 'Cash sales' : 'Charge sales'}</p>}
              <DocumentTotals totals={review.totals} currency={review.currency} />
              {review.permitBlock && <p className="doc-warning">{review.permitBlock}</p>}
              {!review.seriesConfigured && <div className="doc-warning doc-stack">
                <p>This transaction needs an effective numbering series.</p>
                {canManageCompany
                  ? <Link className="text-link" to={numberingPath} target="_blank" rel="noreferrer">Open numbering in a new tab</Link>
                  : <p>Ask EMBM to set up document numbering.</p>}
                <Button type="button" variant="light" onClick={() => void preview('totals')}>Recheck numbering</Button>
              </div>}
              {!order && <p><strong>Recipient</strong> · {review.recipient ?? 'No authorized customer email'}</p>}
              {!order && !review.senderConfigured && <div className="doc-warning doc-stack">
                <p>{review.senderProvider && review.senderProvider !== 'platform'
                  ? 'This company’s sender settings are saved. Live provider authorization is pending.'
                  : options.development ? 'Save a platform sender with a .test address for the development mailbox.'
                    : 'Live sender authorization is pending.'}</p>
                {canManageCompany && <Link className="text-link" to="/portal/client/delivery" target="_blank" rel="noreferrer">Open sender settings in a new tab</Link>}
              </div>}
              {!order && !review.recipientReady && <p className="doc-warning">{review.recipient
                ? 'The development mailbox requires an authorized .test recipient.'
                : 'Add an email under Master Data → Customers or select an authorized address in Delivery options.'}</p>}
              {!order && missingCredits && <p className="doc-warning">{options.canBuyCredits
                ? 'Buy Save & Send Credits to continue.'
                : 'Ask the Account Owner to add Save & Send Credits.'}</p>}
              {!order && options.canCommit && review.seriesConfigured &&
                (!review.senderConfigured || !review.recipientReady || missingCredits) &&
                <Button type="button" variant="light" onClick={() => void preview('totals')}>Refresh review</Button>}
            </div>}
            {!order && <p className="doc-note">{billingCharge === null
              ? <>{review?.availableCredits ?? options.availableCredits ?? 0} credits available · 1 per Save &amp; Send</>
              : <>Pay as you go · <Money amount={billingCharge} /> to post this {documentLabels[type]}</>}</p>}
            {!order && missingCredits && options.canBuyCredits &&
              <a className="text-link" href="/portal/client/credits#buy-credits" target="_blank" rel="noreferrer">Buy Credits in a new tab</a>}
            {review && !order && <div className="doc-actions doc-preview-actions">
              <Button type="button" variant="ghost" onClick={() => void preview('pdf')}>Preview PDF</Button>
              <Button type="button" variant="ghost" onClick={() => void preview('email')}>Preview email</Button>
              {pdf && <a className="text-link" href={pdf} download={type + '-preview.pdf'}>Download preview PDF</a>}
            </div>}
            {review && <details><summary>Calculation details</summary>
              <div className="doc-review-details">
                <details><summary>Customer and document details</summary>
                  <dl className="workspace-definitions">{[
                    ['Customer code', review.customerCode], ['TIN', review.parties.customer.tin], ['RDO', review.parties.customer.rdo],
                    ['Taxpayer classification', review.parties.customer.classification], ['VAT status', review.parties.customer.vatStatus],
                    ['Billing address', review.parties.customer.billingAddress ?? review.parties.customer.registeredAddress],
                    ['Email', review.parties.customer.email], ['Contact', review.parties.customer.contact],
                    ['Document number', 'Assigned at commitment'],
                  ].filter(([, value]) => value).map(([name, value]) => <div key={name}><dt>{name}</dt><dd>{value}</dd></div>)}</dl>
                </details>
                <details><summary>Calculated line amounts</summary><LineTable lines={review.lines} /></details>
                <CalculationDetails lines={review.lines} currency={review.currency} />
              </div>
            </details>}
          </aside>
          <div className="doc-posting-bar">
            <div className="doc-posting-status" role="status">
              {busy === 'commit' ? 'Posting transaction…' : review ? <>
                <strong>{review.currency} {transactionNumber(review.totals.amountDue)}</strong>
                <span>{order ? 'Order total' : 'Net amount due'}</span>
                {!ready && <a className="text-link" href="#doc-review-title">Review requirements</a>}
              </> : <span>{canReview ? 'Calculate totals to review the transaction.' :
                credit ? 'Select an invoice and add lines to credit.' : 'Select a customer and enter at least one line.'}</span>}
            </div>
            {review ? options.canCommit && <Button type="button" disabled={!ready} onClick={() => order ? void commit() : setConfirm(true)}>
              <SaveIcon size={16} aria-hidden="true" /> {label}
            </Button> : <Button type="submit" disabled={!canReview}>
              <Calculator size={16} aria-hidden="true" /> {busy === 'totals' ? 'Calculating…' : 'Calculate totals'}
            </Button>}
          </div>
        </fieldset>
      </form>
      {uncertain && <div className="doc-actions">
        <Button variant="light" disabled={!!busy} onClick={() => void recover().catch(() => setError('A committed result is not available yet.'))}>Check commitment result</Button>
        <Button disabled={!!busy} onClick={() => void commit()}>Retry same operation</Button>
      </div>}
    </Card>
    {pdf && <Card className="workspace-card doc-panel">
      <h3>Uncommitted PDF preview</h3>
      <Suspense fallback={<LoadingState label="Loading PDF preview…" />}>
        <DocumentPdfPreview key={pdf} url={pdf} />
      </Suspense>
    </Card>}
    {email && <Card className="workspace-card doc-panel">
      <h3>Email preview</h3><p>Recipient {email.recipient ?? 'Select an authorized address'}</p><strong>{email.subject}</strong>
      {email.brand && <p><strong>{email.brand}</strong></p>}
      <p className="doc-preview-mails">{email.body}</p>
      {email.signature && <p className="doc-preview-mails">{email.signature}</p>}
      {email.footer && <p className="doc-preview-mails">{email.footer}</p>}
    </Card>}
    {review && !order && <Dialog open={confirm} onOpenChange={setConfirm}>
      <DialogContent title={'Review ' + label} description="This document will be permanently committed and cannot be edited or deleted.">
        <dl className="workspace-definitions">
          {[
            ['Document type', documentLabels[type]], ['Customer', review.customerName], ['Date', review.date],
            ['Calculated total', review.currency + ' ' + transactionNumber(review.totals.total)], ['Authorized recipient', review.recipient ?? '—'],
            ['PDF template', review.pdfTemplate?.name ?? '—'], ['Email template', review.emailTemplate?.name ?? '—'],
          ].map(([label, value]) => <div key={label}><dt>{label}</dt><dd>{value}</dd></div>)}
          {review.billingChargePhp === null
            ? <><div><dt>Available credits</dt><dd>{review.availableCredits}</dd></div>
              <div><dt>Credits to consume</dt><dd>{review.credits}</dd></div>
              <div><dt>Remaining credits</dt><dd>{review.remainingCredits}</dd></div></>
            : <div><dt>Pay as you go charge</dt><dd><Money amount={review.billingChargePhp} /></dd></div>}
        </dl><div className="doc-actions">
          <Button type="button" variant="light" onClick={() => setConfirm(false)}>Cancel</Button>
          <Button type="button" onClick={() => void commit()}>Confirm Save &amp; Send</Button>
        </div>
      </DialogContent>
    </Dialog>}
  </div>
}

