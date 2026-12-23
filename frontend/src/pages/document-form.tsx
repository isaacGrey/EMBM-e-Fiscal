import { lazy, Suspense, useCallback, useEffect, useRef, useState, type FormEvent } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Tabs } from 'radix-ui'
import { flushSync } from 'react-dom'
import { Link } from 'react-router-dom'
import { ArrowLeft, Calculator, Check, ClipboardList, FileMinus2, Plus, ReceiptText, Send } from 'lucide-react'
import { Badge, Button, Card, Dialog, DialogContent, DialogTrigger, ErrorState, Field, Input, LoadingState, Money, Select } from '@/components/ui'
import { api, apiBlob, ApiError, errorMessage, manilaDate } from '@/lib/account-api'
import { asText, masterQueryKey, masterRoot, type MasterDetail, type MasterFields, type MasterMenu } from '@/lib/master-data'
import {
  decimalEntry, documentLabels, documentsRoot, procedureName, transactionNumber, type DocumentOptions, type DocumentPreview, type DocumentReceipt,
  type DocumentSourceChoice, type DocumentType, type EmailPreview, type ExternalSource, type ShopeeRefundReview, type SourceDocument, type SourceLine,
} from '@/lib/document-api'
import { Reference } from './master-fields'
import { MasterRecordPanel } from './master-record'
import { AddCustomField, Records } from './master-data'
import { SearchDropdown } from '@/components/search-dropdown'
import { TemplateVariableEditor } from '@/components/template-variable-editor'
import { blankLine, documentCustomDefinitions, documentCustomKind, DocumentCustomFields, DocumentLineFields, type LineDraft } from './document-line-fields'
import { DocumentSourcePicker } from './document-source-picker'
import { CalculationDetails, DocumentTotals, LineTable } from './document-viewer'

const optional = (value: string) => value.trim() || null
const DocumentPdfPreview = lazy(() => import('./document-pdf-preview'))
const leaveWarning = 'Leave this form? Uncommitted document inputs will be lost.'
export const mayChangeDocumentContext = () => window.dispatchEvent(new Event('efiscal-document-context', { cancelable: true }))
const emptyHeader = { remarks: '', adjustmentReason: '', adjustmentKind: 'Return', requestedDeliveryDate: '', shippingAddress: '',
  salesperson: '', purchaseOrderReference: '', externalReference: '', warehouseReference: '' }
const orderInvoiceHeaderFields = ['remarks', 'salesperson', 'purchaseOrderReference', 'externalReference'] as const
const buyerDiscountCategories = ['SeniorCitizen', 'PWD', 'AthleteCoach', 'MedalOfValor', 'SoloParent']
const decimalPattern = /^\d+(?:\.\d{1,8})?$/

function lineErrorMessages(error: unknown) {
  if (!(error instanceof ApiError)) return []
  return Object.entries(error.fields).flatMap(([field, messages]) => {
    const row = /^lines\[(\d+)\]/.exec(field)
    if (row) return messages.map(message => `Line ${Number(row[1]) + 1} · ${message}`)
    return ['lines', 'quantity', 'amount', 'description', 'dimensions', 'vatPricing', 'vatCode', 'vatBasis',
      'withholding', 'documentDiscounts', 'statutoryIdentity'].includes(field) ? messages : []
  })
}

export function DocumentForm({ base, master, type, options, branch, canManageCompany, source, externalKey, historicalReference, shopeeRefund, onCommitted }: {
  base: string; master: string; type: DocumentType; options: DocumentOptions; branch?: string; source: string; externalKey: string; historicalReference: string
  canManageCompany: boolean
  shopeeRefund?: ShopeeRefundReview['evidence'] & { sourceOrderId: string; items: NonNullable<ShopeeRefundReview['items']> }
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
  const [externalSelection, setExternalSelection] = useState(incoming)
  const [pickerOpen, setPickerOpen] = useState(false)
  const [offerSources, setOfferSources] = useState(false)
  const [branchSearch, setBranchSearch] = useState('')
  const [creditableVatWithholding, setCreditableVatWithholding] = useState(false)
  const [compactId, setCompactId] = useState('')
  const [date, setDate] = useState(manilaDate)
  const [branchId, setBranchId] = useState(branch ?? options.branches[0]?.id ?? '')
  const numberingPath = documentsRoot + '/numbering?' + new URLSearchParams({ type, branch: branchId, date })
  const [customerId, setCustomerId] = useState('')
  const [classId, setClassId] = useState('')
  const [currency, setCurrency] = useState('')
  const [priceListId, setPriceListId] = useState('')
  const [paymentTermId, setPaymentTermId] = useState('')
  const [salePayment, setSalePayment] = useState('')
  const [allowPartial, setAllowPartial] = useState(false)
  const [tab, setTab] = useState('items')
  const [header, setHeader] = useState(() => shopeeRefund ? { ...emptyHeader, adjustmentKind: 'PriceAdjustment',
    adjustmentReason: 'Shopee refund ' + shopeeRefund.returnId, externalReference: 'Shopee refund ' + shopeeRefund.returnId } : emptyHeader)
  const [custom, setCustom] = useState<MasterFields>({})
  const [lines, setLines] = useState<LineDraft[]>(credit || source || incoming ? [] : [blankLine(1)])
  const [emailTemplate, setEmailTemplate] = useState('')
  const [personalizing, setPersonalizing] = useState(false)
  const [emailBody, setEmailBody] = useState<string | null>(null)
  const [recipient, setRecipient] = useState('')
  const [calculation, setCalculation] = useState<{ body: string; result: DocumentPreview } | { body: string; failure: unknown }>()
  const [recipientOptions, setRecipientOptions] = useState<{ customer: string; source: string; addresses: string[] }>()
  const [email, setEmail] = useState<EmailPreview>()
  const [pdf, setPdf] = useState('')
  const [confirm, setConfirm] = useState<DocumentPreview>()
  const [dirty, setDirty] = useState(false)
  const [busy, setBusy] = useState('')
  const [error, setError] = useState('')
  const [actionLineErrors, setActionLineErrors] = useState<string[]>([])
  const [uncertain, setUncertain] = useState(false)
  const operation = useRef('')
  const attempted = useRef<DocumentPreview>(null)
  const calculationRequest = useRef<{ body: string; promise: Promise<DocumentPreview> }>(null)
  const form = useRef<HTMLFormElement>(null)
  const nextLine = useRef(2)
  const menu = useQuery({ queryKey: ['master-data', master, 'menu'], queryFn: () => api<MasterMenu>(master), retry: false })
  const dimensionSetup = menu.data?.definitions.find(definition => definition.key === 'dimensions')
  const statutoryPresets = menu.data?.lineDiscountPresets?.filter(x => x.transactionId && x.eligibilityCategory) ?? []
  const compactCategory = !credit && statutoryPresets.find(preset => lines.some(line =>
    line.discountGroupIds?.includes(preset.transactionId!)))?.eligibilityCategory
  const discountIdCategory = compactCategory || (type === 'SalesInvoice'
    ? lines.find(line => buyerDiscountCategories.includes(line.eligibility.category))?.eligibility.category : '')
  const discountDefinition = menu.data?.definitions.find(definition => definition.key === 'discount-groups')
  const discountPresets = menu.data?.fiscalChoices.filter(choice => choice.group === 'Discount') ?? []
  const [discountPresetsOpen, setDiscountPresetsOpen] = useState(false)
  const [discountNotice, setDiscountNotice] = useState('')
  const message = useQuery({ queryKey: ['document-email-message', path, emailTemplate], enabled: !order && personalizing,
    queryFn: () => api<{ body: string; variables: string[] }>(path + '/email-message' + (emailTemplate ? '?template=' + emailTemplate : '')),
    retry: false })
  const sourceScope = customerId ? '?' + new URLSearchParams({ customer: customerId, branch: branchId }) : ''
  const linked = useQuery({ queryKey: ['fiscal-documents', base, 'source', sourceType, sourceId, sourceScope],
    queryFn: () => api<SourceDocument>(base + '/' + sourceType + '/' + sourceId + '/source-lines' + sourceScope), enabled: sourcing === 'internal' && !!sourceId, retry: false })
  const selectedCustomer = customerId || linked.data?.document.customerId || ''
  const customer = useQuery({ queryKey: ['fiscal-documents', master, 'customer', selectedCustomer], retry: false,
    enabled: !!selectedCustomer && (menu.data?.definitions.some(definition => definition.key === 'customers') ?? false),
    queryFn: () => api<MasterDetail>(master + '/customers/' + selectedCustomer) })
  const customerFields = customer.data?.record.data
  const billingAddress = asText(customerFields?.billingAddress) || asText(customerFields?.registeredAddress)
  const customerCurrencyId = asText(customerFields?.currency)
  const customerCurrency = options.currencies.find(choice => choice.id === customerCurrencyId)?.code
  const defaultCurrencyLabel = customer.isFetching && !customerFields ? 'Loading customer default…' : customerCurrencyId
    ? customerCurrency ? customerCurrency + ' · Customer default' : 'Customer default' : 'PHP · Default'
  const amountOnly = credit && header.adjustmentKind === 'PriceAdjustment'
  const openSources = !shopeeRefund && !order && !!selectedCustomer && !!branchId && !!date
  const sourceFilters = new URLSearchParams({ customer: selectedCustomer, branch: branchId,
    q: pickerOpen ? sourceSearch : '', on: date, ...(credit ? { adjustment: header.adjustmentKind } : {}) })
  const pick = useQuery({ queryKey: ['fiscal-documents', base, 'source-lookup', type, sourceFilters.toString()],
    queryFn: () => api<DocumentSourceChoice[]>(path + '/customer-sources?' + sourceFilters),
    enabled: openSources, retry: false })
  const sourceKey = externalSelection || (!credit ? 'sample-order' : '')
  const external = useQuery({ queryKey: ['fiscal-documents', base, 'external-source', type, sourceKey, sourceScope],
    queryFn: () => api<ExternalSource>(base + (credit ? '/historical-credit/' : '/external-order/') + encodeURIComponent(sourceKey) + sourceScope),
    enabled: sourcing === 'external' && !!sourceKey, retry: false })
  const sourceCurrency = sourcing === 'internal' ? linked.data?.document.currency : external.data?.currency
  const seeded = useRef('')
  const native = linked.data
  const sourceClass = sourcing === 'internal' ? native?.class : undefined
  const nativeOrderInvoice = type === 'SalesInvoice' && sourcing === 'internal'
  const chosenClass = credit ? sourceClass?.id || classId : classId
  const requireClass = options.branches.some(branch => branch.id === branchId && branch.requireClass)
  const connected = external.data
  const selectedSource = sourcing === 'internal' ? native?.document : sourcing === 'external' ? connected : undefined
  const selectedNumber = selectedSource?.number
  const enteredCustomer = customerId || native?.document.customerId || connected?.customerId || ''
  const currentSource = sourcing === 'internal' ? sourceId : sourcing === 'external' ? sourceKey : ''

  function externalCreditLine(key: string): SourceLine | undefined {
    const line = connected?.lines.find(item => item.key === key)
    if (!line) return undefined
    return { id: line.key, itemId: line.itemId, itemCode: line.itemCode ?? 'Original line', description: line.description ?? '',
      unitId: line.unitId, unitCode: line.unitCode ?? '', remainingQuantity: line.remainingQuantity, quantity: line.quantity,
      remainingAmount: line.remainingAmount ?? '0', usedQuantity: '0', usedAmount: '0', unitPrice: line.unitPrice ?? '',
      vatPricing: line.vatPricing, vatCode: line.vatCode, discount: line.discount }
  }

  function externalLine(line: ExternalSource['lines'][number]): Partial<LineDraft> {
    return {
      itemId: line.itemId, unitId: line.unitId, externalLineKey: line.key, description: line.description ?? '',
      quantity: amountOnly ? '' : decimalEntry(line.remainingQuantity),
      adjustmentAmount: amountOnly ? decimalEntry(line.remainingAmount ?? '') : '',
      unitPrice: decimalEntry(line.unitPrice ?? ''), vatPricing: line.vatPricing ?? '', taxGroupId: line.taxGroupId ?? '',
      discountGroupIds: line.hasDiscount === false ? [] : null,
    }
  }

  function nativeLine(line: SourceLine): Partial<LineDraft> {
    return {
      itemId: line.itemId, unitId: line.unitId, sourceLineId: line.id, description: line.description,
      quantity: amountOnly ? '' : decimalEntry(line.remainingQuantity),
      adjustmentAmount: amountOnly ? decimalEntry(shopeeRefund ? String(Math.min(shopeeRefund.amount, Number(line.remainingAmount))) : line.remainingAmount) : '',
      unitPrice: decimalEntry(line.unitPrice), taxGroupId: line.taxGroupId ?? '', vatPricing: line.vatPricing ?? '',
      vatCodeSelection: line.vatCodeSelection ?? '', vatBasis: line.vatBasis ?? '',
      discountGroupIds: line.lineDiscountIds ?? null, manualDiscount: line.manualDiscount,
      whtRate: !credit && line.whtRate != null ? String(line.whtRate) : '',
    }
  }

  function eligible(line: Pick<SourceLine, 'remainingQuantity' | 'remainingAmount' | 'eligibleForCredit'>) {
    return (!credit || line.eligibleForCredit !== false && Number(line.remainingAmount) > 0) &&
      (amountOnly || Number(line.remainingQuantity) > 0)
  }

  useEffect(() => {
    if (!offerSources || !openSources || !pick.isFetched || pick.isFetching) return
    setOfferSources(false)
    if (pick.data?.length) setPickerOpen(true)
  }, [offerSources, openSources, pick.data, pick.isFetched, pick.isFetching])

  useEffect(() => {
    const seedKey = sourcing + ':' + currentSource + ':' + amountOnly
    if (seeded.current === seedKey || !(sourcing === 'internal' && native || sourcing === 'external' && connected)) return
    seeded.current = seedKey
    if (sourcing === 'internal' && native && source === native.document.id) setBranchId(native.document.branchId)
    if (shopeeRefund) {
      const matches = shopeeRefund.items.map(item => {
        const candidates = native?.lines.filter(line => line.itemCode === item.sku && eligible(line)) ?? []
        return candidates.length === 1 && item.amount && item.amount <= Number(candidates[0].remainingAmount)
          ? { line: candidates[0], amount: item.amount } : null
      })
      const exact = amountOnly && matches.every(match => match !== null) && new Set(matches.map(match => match?.line.id)).size === matches.length
        && matches.reduce((cents, match) => cents + Math.round(match.amount * 100), 0) === Math.round(shopeeRefund.amount * 100)
      setLines(exact ? matches.map(({ line, amount }) => ({ ...blankLine(nextLine.current++), ...nativeLine(line), adjustmentAmount: decimalEntry(String(amount)) })) : [])
      return
    }
    if (nativeOrderInvoice && native) setClassId(native.class?.id ?? '')
    const defaults = type === 'SalesInvoice' && sourcing === 'internal' ? native?.invoiceDefaults : null
    if (defaults) {
      setCreditableVatWithholding(defaults.creditableVatWithholding)
      setPaymentTermId(defaults.paymentTermId ?? '')
      setSalePayment('')
      setHeader(previous => ({
        ...previous, remarks: defaults.remarks ?? '', salesperson: defaults.salesperson ?? '',
        purchaseOrderReference: defaults.purchaseOrderReference ?? '', externalReference: defaults.externalReference ?? '',
      }))
    }
    if (sourcing === 'external' && connected?.branchId) setBranchId(connected.branchId)
    const mapped = sourcing === 'internal' && native ? native.lines.filter(eligible).map(nativeLine) :
      (connected?.lines ?? []).filter(line => amountOnly ? Number(line.remainingAmount) > 0 : Number(line.remainingQuantity) > 0)
        .map(externalLine)
    setLines(mapped.map(line => ({ ...blankLine(nextLine.current++), ...line })))
  }, [sourcing, currentSource, amountOnly, native, connected, source, credit, type, nativeOrderInvoice, shopeeRefund])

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
    setDirty(true); setEmail(undefined); setPdf(''); setError('')
    setActionLineErrors([])
    operation.current = ''
  }
  function clearOrderInvoiceDefaults() {
    if (!nativeOrderInvoice) return
    setClassId(current => current === sourceClass?.id ? '' : current)
    const defaults = native?.invoiceDefaults
    if (!defaults) return
    setPaymentTermId(current => current === defaults.paymentTermId ? '' : current)
    setHeader(previous => {
      const next = { ...previous }
      for (const key of orderInvoiceHeaderFields) {
        if (previous[key] === defaults[key]) next[key] = ''
      }
      return next
    })
  }
  function changeSource(value: string) {
    clearOrderInvoiceDefaults()
    modify(); setSourcing(value); setSourceId(''); setExternalSelection(''); seeded.current = ''; setCustomerId(enteredCustomer); setSourceSearch(''); setRecipientOptions(undefined); setRecipient('')
    setCurrency('')
    setCreditableVatWithholding(false)
    setCompactId('')
    if (value === 'external' || sourcing === 'external') { setEmailBody(null); setPersonalizing(false) }
    setLines(value === 'direct' ? [blankLine(nextLine.current++)] : [])
  }
  function changeCustomer(value: string) {
    if (value === selectedCustomer) return
    clearOrderInvoiceDefaults()
    modify(); setCustomerId(value); setSourceId(''); setExternalSelection(''); seeded.current = ''; setSourceSearch('')
    setPickerOpen(false); setOfferSources(!!value && !order); setRecipient(''); setRecipientOptions(undefined)
    setEmailBody(null); setPersonalizing(false)
    setCurrency(''); setPriceListId(''); setPaymentTermId(''); setSalePayment('')
    if (order) setHeader(previous => ({ ...previous, shippingAddress: '' }))
    setCreditableVatWithholding(false)
    setCompactId('')
    if (sourcing !== 'direct') {
      setLines(credit ? [] : [blankLine(nextLine.current++)])
      if (!credit) setSourcing('direct')
    } else {
      setLines(current => current.map(line => ({ ...line, whtRate: '', eligibility: { ...blankLine(line.key).eligibility, category: line.eligibility.category } })))
    }
  }
  function selectSource(row: DocumentSourceChoice) {
    setPickerOpen(false); setOfferSources(false); setSourceSearch('')
    if (row.id === currentSource) return
    clearOrderInvoiceDefaults()
    modify(); seeded.current = ''; setCustomerId(enteredCustomer); setRecipient(''); setRecipientOptions(undefined)
    setSourcing(row.kind === 'Native' ? 'internal' : 'external')
    setSourceId(row.kind === 'Native' ? row.id : '')
    setExternalSelection(row.kind === 'Native' ? '' : row.id)
    setLines([]); setCurrency(''); setPriceListId('')
    setCreditableVatWithholding(false)
    setCompactId('')
    setTab('items')
  }

  function changeBranch(value: string) {
    if (value === branchId) return
    if (currentSource) changeSource(credit ? 'internal' : 'direct')
    else modify()
    setBranchId(value)
    setClassId('')
    if (!order && enteredCustomer) setOfferSources(true)
  }

  function changeCurrency(value: string) {
    if (value === currency) return
    modify()
    setCurrency(value)
    const nextCurrency = value || sourceCurrency
    if (!nativeOrderInvoice || nextCurrency === (currency || sourceCurrency)) return
    setPriceListId('')
    if (nextCurrency !== 'PHP') setCreditableVatWithholding(false)
    setLines(previous => previous.map(line => ({
      ...line, unitPrice: '', whtRate: nextCurrency === 'PHP' ? line.whtRate : '',
      manualDiscount: line.manualDiscount?.method === 'Fixed' ? null : line.manualDiscount,
    })))
  }

  function changeHeader(key: keyof typeof header, value: string) {
    modify(); setHeader(previous => ({ ...previous, [key]: value }))
  }
  function append(line: Partial<LineDraft> = {}) {
    modify()
    const row = { ...blankLine(nextLine.current++), ...line }
    setLines(previous => previous.length >= 100 ? previous : [...previous, row])
    if (sourcing === 'direct') requestAnimationFrame(() => document.getElementById('document-line-' + row.key + '-item')?.focus())
  }
  function input() {
    return {
      action: order ? 'CommitOnly' : 'CommitAndSend', date, branchId,
      customerId: optional(enteredCustomer), classId: optional(chosenClass),
      keepSourceClass: nativeOrderInvoice ? false : undefined,
      currency: sourcing === 'direct' || nativeOrderInvoice ? optional(currency) : null,
      priceListId: credit ? null : optional(priceListId), paymentTermId: credit || salePayment === 'Cash' ? null : optional(paymentTermId),
      salePayment: type === 'SalesInvoice' ? optional(salePayment) : null,
      sourceDocumentId: sourcing === 'internal' ? optional(sourceId) : null, externalOrderKey: sourcing === 'external' && !credit ? external.data?.key : null,
      historicalInvoiceReferenceId: sourcing === 'external' && credit ? external.data?.key : null,
      shopeeRefund: shopeeRefund ? { sourceOrderId: shopeeRefund.sourceOrderId, returnId: shopeeRefund.returnId } : undefined,
      recipient: order ? null : optional(recipient),
      emailTemplateId: order ? null : optional(emailTemplate),
      emailBody: order ? null : emailBody,
      creditableVatWithholding: !credit && creditableVatWithholding,
      attestedStatutoryIdNumber: compactCategory ? compactId.trim() : null,
      statutoryIdentity: type === 'SalesInvoice' && discountIdCategory
        ? { category: discountIdCategory, idNumber: compactId.trim() } : null,
      remarks: optional(header.remarks), adjustmentReason: credit ? optional(header.adjustmentReason) : null,
      adjustmentKind: credit ? header.adjustmentKind : null, requestedDeliveryDate: order ? optional(header.requestedDeliveryDate) : null,
      shippingAddress: order ? optional(header.shippingAddress) : null, salesperson: optional(header.salesperson),
      purchaseOrderReference: optional(header.purchaseOrderReference), externalReference: optional(header.externalReference),
      warehouseReference: order ? optional(header.warehouseReference) : null, allowPartial: order && allowPartial, custom,
      lines: lines.map(line => ({
        itemId: line.itemId || '00000000-0000-0000-0000-000000000000', unitId: optional(line.unitId),
        quantity: amountOnly ? null : optional(decimalEntry(line.quantity.trim())),
        unitPrice: credit ? null : optional(decimalEntry(line.unitPrice.trim())),
        taxGroupId: credit ? null : optional(line.taxGroupId), vatCode: credit ? null : optional(line.vatCodeSelection ?? ''),
        vatBasis: !credit && ['ZRT', 'EXT'].includes(line.vatCodeSelection ?? '') ? optional(line.vatBasis ?? '') : null,
        vatPricing: !credit && (sourcing === 'direct' || nativeOrderInvoice) ? optional(line.vatPricing ?? '') : null,
        discountGroupIds: credit ? null : line.discountGroupIds,
        manualDiscount: !credit && line.manualDiscount ? { ...line.manualDiscount, value: decimalEntry(line.manualDiscount.value.trim()) } : null,
        eligibility: !credit && line.eligibility.category ? { ...line.eligibility, quantity: optional(line.eligibility.quantity) } : null,
        sourceLineId: optional(line.sourceLineId), externalLineKey: optional(line.externalLineKey),
        whtRate: !credit && line.whtRate ? Number(line.whtRate) : null,
        adjustmentAmount: amountOnly ? optional(decimalEntry(line.adjustmentAmount.trim())) : null, description: optional(line.description), memo: optional(line.memo),
        projectId: optional(line.projectId), departmentId: optional(line.departmentId), locationId: optional(line.locationId),
        accountId: optional(line.accountId), custom: line.custom,
      })),
    }
  }
  const inputErrors = lines.flatMap((line, index) => {
    const messages: string[] = []
    const row = `Line ${index + 1} · `
    const quantity = decimalEntry((amountOnly ? line.adjustmentAmount : line.quantity).trim())
    const price = decimalEntry(line.unitPrice.trim())
    if (!line.itemId && (enteredCustomer || lines.length > 1)) messages.push(row + 'Select an item or service.')
    if (!decimalPattern.test(quantity) || Number(quantity) <= 0)
      messages.push(row + (amountOnly ? 'Enter a credit amount greater than zero.' : 'Enter a quantity greater than zero.'))
    if (!credit && price && !decimalPattern.test(price)) messages.push(row + 'Enter a non-negative unit price.')
    if (nativeOrderInvoice && currency && sourceCurrency && currency !== sourceCurrency && !price)
      messages.push(row + 'Enter a unit price in ' + currency + '.')
    if (!credit && sourcing === 'direct' && line.vatPricing === 'Exclusive' && !line.vatCodeSelection && !line.taxGroupId)
      messages.push(row + 'Select 12%, ZRT, EXT or NVT.')
    if (line.manualDiscount) {
      const value = decimalEntry(line.manualDiscount.value.trim())
      const percent = line.manualDiscount.method === 'Percentage'
      if (!decimalPattern.test(value) || percent && Number(value) > 100)
        messages.push(row + (percent ? 'Enter a discount from 0% to 100%.' : 'Enter a non-negative discount amount.'))
    }
    return messages
  })
  const basisErrors = type === 'SalesInvoice' ? lines.flatMap((line, index) => {
    if (line.vatBasis?.trim()) return []
    const proof = line.eligibility
    if (line.vatCodeSelection === 'ZRT' && !(proof.category === 'DirectExport' && proof.itemCovered && proof.supportingEvidenceChecked))
      return [`Line ${index + 1} · Enter the zero-rating basis.`]
    if (line.vatCodeSelection === 'EXT' && !(proof.category === 'CoveredPublication' && proof.itemCovered && proof.supportingEvidenceChecked))
      return [`Line ${index + 1} · Enter the VAT exemption basis.`]
    return []
  }) : []
  const canPrice = lines.length > 0 && lines.every(line => !!line.itemId) && !inputErrors.length &&
    !!branchId && !!date && (!discountIdCategory || !!compactId.trim()) && (!requireClass || !!chosenClass) && (!credit || !!header.adjustmentReason.trim()) &&
    (sourcing === 'direct' ? !!customerId : sourcing === 'internal' ? !!linked.data : !!external.data && !external.data.financialReview)
  const payload = input()
  const canReview = canPrice
  const body = canReview ? JSON.stringify(payload) : ''
  const review = calculation?.body === body && 'result' in calculation ? calculation.result : undefined
  const calculationFailed = calculation?.body === body && 'failure' in calculation
  const failure = calculationFailed ? calculation.failure : undefined
  const previewLineErrors = lineErrorMessages(failure)
  const gridErrors = [...new Set([...inputErrors, ...basisErrors,
    ...(discountIdCategory && !compactId.trim() ? ['Enter the discount ID number for the selected statutory discount.'] : []),
    ...previewLineErrors, ...actionLineErrors])]
  const calculationError = calculationFailed && !previewLineErrors.length ? errorMessage(failure) : ''
  const calculating = !!body && !review && !calculationFailed
  const showCwht = creditableVatWithholding || credit
  function showFailure(failure: unknown) {
    const messages = lineErrorMessages(failure)
    if (messages.length) { setActionLineErrors(messages); setTab('items') }
    else setError(errorMessage(failure))
  }
  const recipientSource = sourceId || (sourcing === 'external' ? sourceKey : '')
  const authorizedRecipients = recipientOptions?.customer === selectedCustomer && recipientOptions.source === recipientSource
    ? recipientOptions.addresses : []
  const calculate = useCallback((body: string) => {
    if (calculationRequest.current?.body === body) return calculationRequest.current.promise
    const promise = api<DocumentPreview>(path + '/preview', 'POST', JSON.parse(body)).finally(() => {
      if (calculationRequest.current?.promise === promise) calculationRequest.current = null
    })
    calculationRequest.current = { body, promise }
    return promise
  }, [path])
  useEffect(() => {
    if (!body) return
    let cancelled = false
    const timer = window.setTimeout(async () => {
      try {
        const result = await calculate(body)
        if (cancelled) return
        setCalculation({ body, result })
        setRecipientOptions({ customer: selectedCustomer, source: recipientSource, addresses: result.recipients })
      } catch (failure) {
        if (!cancelled) setCalculation({ body, failure })
      }
    }, 240)
    return () => { cancelled = true; window.clearTimeout(timer) }
  }, [body, calculate, recipientSource, selectedCustomer])

  async function preview(kind: 'totals' | 'pdf' | 'email') {
    setBusy(kind); setError(''); setActionLineErrors([])
    try {
      if (kind === 'totals') {
        const result = await calculate(body)
        setCalculation({ body, result })
        setRecipientOptions({ customer: selectedCustomer, source: recipientSource, addresses: result.recipients })
        return result
      } else if (kind === 'pdf') {
        const bytes = await apiBlob(path + '/pdf-preview', 'POST', payload)
        setPdf(URL.createObjectURL(bytes))
      } else setEmail(await api<EmailPreview>(path + '/email-preview', 'POST', payload))
    } catch (failure) { showFailure(failure) }
    finally { setBusy('') }
  }
  async function done(doc: DocumentReceipt) {
    setDirty(false); setUncertain(false); setConfirm(undefined)
    await Promise.all([client.invalidateQueries({ queryKey: ['fiscal-documents', base] }), client.invalidateQueries({ queryKey: ['commercial'] })])
    onCommitted(doc)
  }
  async function recover() {
    const result = await api<DocumentReceipt>(base + '/commit-result/' + operation.current)
    await done(result)
  }
  async function commit(approved: DocumentPreview) {
    operation.current ||= crypto.randomUUID()
    attempted.current = approved
    setConfirm(undefined); setBusy('commit'); setError('')
    try {
      const result = await api<DocumentReceipt>(path + '/commit', 'POST', { key: operation.current, confirmation: approved.confirmation, document: payload })
      await done(result)
    } catch (failure) {
      if (!(failure instanceof ApiError) || failure.status >= 500) {
        try { await recover() }
        catch { setUncertain(true); setError('Commitment status is uncertain. Check the result or retry with the same operation key.') }
      } else showFailure(failure)
    } finally { setBusy('') }
  }

  const billingCharge = review ? review.billingChargePhp : options.billingChargePhp
  const missingCredits = !!review && (review.availableCredits ?? 0) < review.credits
  const canPost = (result: DocumentPreview) => options.canCommit && result.issuanceAllowed !== false && !basisErrors.length && result.seriesConfigured && !result.permitBlock &&
    (order || result.senderConfigured && result.recipientReady && (result.availableCredits ?? 0) >= result.credits)
  const label = procedureName(type)
  const DocumentIcon = order ? ClipboardList : credit ? FileMinus2 : ReceiptText
  const SaveIcon = order ? Check : Send
  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy || uncertain || !canReview || basisErrors.length || !options.canCommit) return
    const result = review ?? await preview('totals')
    if (!result || !canPost(result)) return
    if (order) await commit(result)
    else setConfirm(result)
  }
  const emailChoice =
    <Field id="doc-template-email" label="Email template">
      <Select id="doc-template-email" value={emailTemplate} onChange={e => { modify(); setEmailTemplate(e.target.value) }}>
        <option value="">Company default</option>{options.templates.filter(t => t.kind === 'email').map(x =>
          <option value={x.id} key={x.id}>{x.name} · v{x.currentVersion}{x.isDefault ? ' · Default' : ''}</option>)}</Select>
    </Field>

  return <Dialog open={discountPresetsOpen} onOpenChange={setDiscountPresetsOpen}>
  <div className="doc-stack doc-workstation">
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
      <form ref={form} className="doc-form" onSubmit={submit} onInvalidCapture={event => {
        const target = event.target as HTMLElement
        const panel = target.closest<HTMLElement>('[data-document-tab][data-state="inactive"]')?.dataset.documentTab
        if (panel) flushSync(() => setTab(panel))
        let section = target.closest('details')
        while (section) {
          section.open = true
          section = section.parentElement?.closest('details') ?? null
        }
      }}>
        <fieldset className={type === 'SalesInvoice' && pdf && !confirm ? 'doc-layout doc-fieldset doc-invoice-preview-layout' : 'doc-layout doc-fieldset'} disabled={!!busy || uncertain}>
          <div className="doc-entry-fields doc-stack">
            <div className="doc-compact-header" role="group" aria-label="Transaction header">
                {shopeeRefund ? <Field id="doc-customer" label="Customer"><Input id="doc-customer" readOnly value={linked.data?.document.customerName ?? ''} /></Field>
                  : <Reference base={master} id="doc-customer" label="Customer" kind="customers"
                      value={enteredCustomer} required emptyLabel="Choose customer" onChange={changeCustomer} />}
                <Field id="doc-branch" label="Document branch">
                  {shopeeRefund ? <Input id="doc-branch" readOnly value={options.branches.find(row => row.id === linked.data?.document.branchId)?.name ?? ''} />
                    : <SearchDropdown id="doc-branch" label="Document branch" value={branchId} emptyLabel="Select branch" onSearch={setBranchSearch}
                    options={options.branches.filter(x => !branchSearch || x.id === branchId ||
                      (x.code + ' ' + x.name).toLowerCase().includes(branchSearch.trim().toLowerCase()))
                      .map(x => ({ value: x.id, label: x.code + ' · ' + x.name }))}
                    choose={changeBranch} />}
                </Field>
                <Field id="doc-currency" label="Currency">
                  {sourcing === 'direct' || nativeOrderInvoice ? <SearchDropdown id="doc-currency" label="Currency"
                    value={currency || (nativeOrderInvoice ? sourceCurrency ?? '' : '')}
                    emptyLabel={nativeOrderInvoice ? 'From Sales Order' : defaultCurrencyLabel} onSearch={() => {}}
                    options={[{ value: 'PHP', label: 'PHP · Philippine Peso' },
                      ...options.currencies.filter(choice => choice.code !== 'PHP').map(choice => ({ value: choice.code, label: choice.code + ' · ' + choice.name }))]}
                    choose={changeCurrency} />
                    : <Input id="doc-currency" readOnly value={sourceCurrency ?? ''} placeholder="From source" />}
                </Field>
                {credit && sourceClass ? <Field id="doc-class" label="Class"><Input id="doc-class" readOnly
                  value={sourceClass.code + ' · ' + sourceClass.name} /></Field> :
                  <Reference base={master} id="doc-class" label="Class" kind="dimensions" dimensionType="Class"
                    value={classId} required={requireClass} emptyLabel={requireClass ? 'Select a Class' : 'Optional'}
                    onChange={value => { modify(); setClassId(value) }} />}
                {!credit && !external.data?.marketplace && <div className="field doc-government-field">
                  <label htmlFor="doc-cwht">Government transaction</label>
                  <label className="doc-check doc-cwt-toggle"><input id="doc-cwht" type="checkbox" checked={creditableVatWithholding}
                    onChange={event => { modify(); setCreditableVatWithholding(event.target.checked) }} /> CWHT (5%)</label>
                </div>}
                <Field id="doc-date" label="Document date"><Input id="doc-date" type="date" value={date}
                  onChange={e => {
                    modify()
                    setDate(e.target.value)
                  }} required /></Field>
            </div>
            {(credit || selectedNumber || (openSources && !!pick.data?.length)) && <div className="doc-source-header">
                {shopeeRefund && <div>
                  <p className="doc-source-reference">Shopee order {shopeeRefund.orderId} · Refund {shopeeRefund.returnId} · PHP {transactionNumber(String(shopeeRefund.amount))}</p>
                  {selectedNumber && <Link className="text-link" to={documentsRoot + '/SalesInvoice/' + sourceId}>Original Sales Invoice {selectedNumber}</Link>}
                  {!!shopeeRefund.items.length && <ul>{shopeeRefund.items.map((item, index) => <li key={index}>{item.sku} · Qty {item.quantity}
                    {item.amount != null && ' · PHP ' + transactionNumber(String(item.amount))}</li>)}</ul>}
                  <p>Choose the original invoice lines and review the adjustment before Save &amp; Send.</p>
                </div>}
                {!shopeeRefund && !order && openSources && (selectedNumber || !!pick.data?.length) && <div className="doc-actions">
                  <Button type="button" variant="light" onClick={() => { setSourceSearch(''); setPickerOpen(true) }}>
                    {selectedNumber ? 'Change source' : credit ? 'Choose Sales Invoice' : 'Choose Sales Order'}
                  </Button>
                  {selectedNumber && <span className="doc-source-reference">{credit ? 'Sales Invoice ref ' : 'Sales Order ref '}<span>{selectedNumber}</span></span>}
                  {!credit && currentSource && <Button type="button" variant="ghost" onClick={() => changeSource('direct')}>Use direct entry</Button>}
                </div>}
                {credit && <>
                  <Field id="adjustment-kind" label="Adjustment type"><Select id="adjustment-kind" value={header.adjustmentKind}
                    onChange={e => changeHeader('adjustmentKind', e.target.value)}><option value="Return">Quantity return</option>
                    <option value="PriceAdjustment">Price adjustment amount</option></Select></Field>
                </>}
            </div>}
            {(!pickerOpen && pick.isError || linked.isError) && <ErrorState>{errorMessage(pick.error ?? linked.error)}</ErrorState>}
            {pickerOpen && <DocumentSourcePicker credit={credit} rows={pick.data ?? []} search={sourceSearch} setSearch={setSourceSearch}
              loading={pick.isFetching} error={pick.isError ? errorMessage(pick.error) : undefined}
              select={selectSource} close={() => { setPickerOpen(false); setSourceSearch('') }} />}
            <Tabs.Root className="doc-entry-tabs" value={tab} onValueChange={setTab}>
              <Tabs.List className="doc-entry-tablist" aria-label="Transaction entry">
                <Tabs.Trigger value="items">Items</Tabs.Trigger>
                <Tabs.Trigger value="terms">Terms &amp; references</Tabs.Trigger>
                <Tabs.Trigger value="fields">Dimensions &amp; fields</Tabs.Trigger>
                {!order && <Tabs.Trigger value="delivery">Delivery</Tabs.Trigger>}
              </Tabs.List>
              <Tabs.Content value="items" className="doc-entry-tabpanel" data-document-tab="items" forceMount>
                {sourcing === 'internal' && linked.data && <details key={sourceId} className="doc-source-options" open={shopeeRefund ? true : undefined}>
                  <summary>Available lines from {linked.data.document.number}</summary>
                  <ul className="doc-source-lines">{linked.data.lines.map(line => <li key={line.id}>
                    <div><strong>{line.itemCode}</strong> · {line.description}
                      <small>{transactionNumber(line.remainingQuantity)} {line.unitCode} remaining{credit && ' · ' + linked.data.document.currency + ' ' + transactionNumber(line.remainingAmount) + ' creditable'}</small>
                    </div>
                    <Button type="button" variant="light"
                      disabled={!eligible(line) || lines.some(row => row.sourceLineId === line.id)}
                      onClick={() => append(nativeLine(line))}>Add {line.itemCode} from source</Button>
                  </li>)}</ul>
                  <Link className="text-link" to={documentsRoot + '/' + sourceType + '/' + sourceId} target="_blank" rel="noreferrer">View source document</Link>
                </details>}
              {sourcing === 'external' && (external.isError ? <ErrorState>{errorMessage(external.error)}</ErrorState> : external.data && <div className="doc-stack doc-source-options">
                <p>{external.data.number} · {external.data.connector}</p>{credit && external.data.lines.map(line => <p key={line.key}>Remaining eligible quantity {transactionNumber(line.remainingQuantity)} · PHP {transactionNumber(line.remainingAmount)}</p>)}{external.data.financialReview && <ErrorState>{external.data.financialReview}</ErrorState>}
                {external.data.marketplace && <p>Invoice total PHP {transactionNumber(external.data.marketplace.invoiceTotal)} · Marketplace settlement PHP {transactionNumber(external.data.marketplace.settlement)}</p>}
                <div className="doc-actions">{external.data.lines.map(line =>
                  <Button type="button" variant="light" key={line.key} disabled={(amountOnly ? Number(line.remainingAmount) <= 0 : Number(line.remainingQuantity) <= 0) || lines.some(row => row.externalLineKey === line.key)}
                    onClick={() => append(externalLine(line))}>{incoming ? 'Add connected source line' : 'Add simulated source line'}</Button>)}</div></div>)}
            <section className="doc-entry" aria-labelledby="doc-entry-title">
              <div className="doc-entry-header">
                <h2 id="doc-entry-title">{credit ? 'Lines to credit' : 'Line items'}</h2>
                <div className="doc-actions">
                  {!credit && discountDefinition && discountPresets.length > 0 &&
                    <DialogTrigger asChild><Button type="button" variant="light">Discount presets</Button></DialogTrigger>}
                  {sourcing === 'direct' && menu.data?.definitions.some(definition => definition.key === 'items' && definition.canWrite) &&
                    <Link className="text-link" to={masterRoot + '/items'} target="_blank" rel="noreferrer">Manage items</Link>}
                  <span className="doc-note">{lines.length} {lines.length === 1 ? 'line' : 'lines'}</span>
                </div>
              </div>
              <div id="doc-line-errors" aria-live="polite">
                {gridErrors.length > 0 && <ul className="doc-line-errors" aria-label="Line item errors">
                  {gridErrors.map(message => <li key={message}>{message}</li>)}
                </ul>}
              </div>
              <div className={showCwht ? 'doc-grid-scroll doc-grid-with-cwt' : 'doc-grid-scroll'} role="region" aria-label="Transaction line grid"
                aria-describedby={gridErrors.length ? 'doc-line-errors' : undefined} tabIndex={0}>
              <div className="doc-line-grid doc-column-headings" aria-hidden="true">
                <span></span><span>Item or Service</span><span>Qty</span>
                <span>UOM</span><span>Unit Price</span><span>Discount Preset</span><span>Discount Rate / Amount</span><span>VAT Inclusive/Exclusive</span><span>VAT Code</span><span>WHT</span>
                {showCwht && <span className="doc-cwt-amount">{credit ? 'CWHT' : 'CWHT (5%)'}</span>}
                <span>Amount{review ? ' (' + review.currency + ')' : ''}</span>
                <span>Memo</span><span>Project</span><span>Department</span><span>Location</span><span>Accounting account</span>
              </div>
              {lines.map((line, index) => <DocumentLineFields key={line.key} line={line} index={index} calculated={review?.lines.find(result => result.position === index + 1)} type={type} master={master} menu={menu.data} showCwt={showCwht}
                fixedVatLocked={!!external.data?.marketplace}
                linked={sourcing !== 'direct'} canEditVatPricing={sourcing === 'direct' || nativeOrderInvoice}
                canChangeInclusiveVatCode={nativeOrderInvoice}
                source={line.sourceLineId ? linked.data?.lines.find(x => x.id === line.sourceLineId) :
                  credit && line.externalLineKey ? externalCreditLine(line.externalLineKey) : undefined} amountOnly={amountOnly}
                change={value => {
                  modify()
                  const hasPreset = (ids: string[] | null) => statutoryPresets.some(preset => ids?.includes(preset.transactionId!))
                  if (hasPreset(line.discountGroupIds) && (value.itemId !== undefined && value.itemId !== line.itemId ||
                    value.quantity !== undefined && decimalEntry(value.quantity) !== decimalEntry(line.quantity)) ||
                    value.discountGroupIds !== undefined && (hasPreset(line.discountGroupIds) || hasPreset(value.discountGroupIds))) {
                    setCompactId('')
                  }
                  const category = value.eligibility?.category
                  if (type === 'SalesInvoice' && category !== undefined && category !== line.eligibility.category &&
                    (buyerDiscountCategories.includes(category) || buyerDiscountCategories.includes(line.eligibility.category))) {
                    setCompactId('')
                  }
                  setLines(current => current.map(item => item.key === line.key ? { ...item, ...value } : item))
                }}
                remove={() => {
                  modify()
                  setLines(previous => previous.filter(x => x.key !== line.key))
                }} />)}
              </div>
              {discountIdCategory && <div className="doc-entry-footer">
                <Field id="doc-discount-buyer-id" label="Discount ID number">
                  <Input id="doc-discount-buyer-id" value={compactId} maxLength={80} autoComplete="off" required
                    aria-describedby={compactCategory ? 'doc-discount-buyer-id-note' : undefined}
                    onChange={event => { modify(); setCompactId(event.target.value) }} />
                </Field>
                {compactCategory && <p id="doc-discount-buyer-id-note" className="doc-note">
                  {discountDefinition?.canWrite
                    ? compactCategory === 'SoloParent'
                      ? 'Entering the ID confirms you checked the Solo Parent ID, booklet, program requirements, and eligibility for the full quantity on each discounted line.'
                      : 'Entering the ID confirms you checked the buyer’s eligibility, supporting documents, and full quantity on each discounted line. Split partially eligible quantities into separate lines.'
                    : 'A user with Manage Discount Groups permission must verify the ID and eligibility.'}
                </p>}
              </div>}
              {!lines.length && <p className="doc-entry-empty">{sourcing === 'direct' ? 'Add a line to enter an item or service.' : sourcing === 'internal' && !selectedCustomer
                ? 'Select a customer to find source documents.' : 'Add the lines to include from the source document.'}</p>}
              {sourcing === 'direct' && <div className="doc-entry-footer">
                <Button type="button" variant="light" disabled={lines.length >= 100} onClick={() => append()}><Plus size={15} aria-hidden="true" /> Add line</Button>
              </div>}
            </section>
            {discountNotice && <p role="status">{discountNotice}</p>}
            </Tabs.Content>
            <Tabs.Content value="terms" className="doc-entry-tabpanel doc-options-panel" data-document-tab="terms" forceMount>
            {!order && !credit && options.development && <Field id="doc-source-mode" label="Invoice source"><Select id="doc-source-mode" value={sourcing} onChange={e => { changeSource(e.target.value); setTab('items') }}>
              <option value="direct">Direct entry</option><option value="internal">From a Sales Order</option>
              <option value="external">{incoming ? 'Connected source order' : 'External Sales Order (test)'}</option>
            </Select></Field>}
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
            <div className="doc-grid doc-core-terms">
              <Field id="doc-salesperson" label="Salesperson"><Input id="doc-salesperson" value={header.salesperson} maxLength={120}
                placeholder="Employee name" onChange={e => changeHeader('salesperson', e.target.value)} /></Field>
              {!credit && <>
                <Reference base={master} id="doc-price-list" label="Price list" kind="price-lists" value={priceListId}
                  onChange={value => { modify(); setPriceListId(value) }} emptyLabel="Use default price list" />
                {salePayment !== 'Cash' && <Reference base={master} id="doc-payment-term" label="Payment terms" kind="payment-terms" value={paymentTermId}
                  onChange={value => { modify(); setPaymentTermId(value) }} emptyLabel="Customer defaults" />}
              </>}
            </div>
            <details className="doc-extra-terms"><summary>Additional references</summary>
            <div className="doc-grid">
              <Field id="doc-purchaseOrderReference" label="Purchase order reference">
                <Input id="doc-purchaseOrderReference" value={header.purchaseOrderReference} maxLength={120}
                  onChange={e => changeHeader('purchaseOrderReference', e.target.value)} /></Field>
              <Field id="doc-externalReference" label="External reference"><Input id="doc-externalReference" readOnly={!!shopeeRefund} value={header.externalReference} maxLength={120}
                onChange={e => changeHeader('externalReference', e.target.value)} /></Field>
              {order && <>
                <Field id="doc-warehouse" label="Warehouse reference"><Input id="doc-warehouse" value={header.warehouseReference} maxLength={100}
                  onChange={e => changeHeader('warehouseReference', e.target.value)} /></Field>
                <Field id="doc-requested-date" label="Requested delivery date"><Input id="doc-requested-date" type="date" value={header.requestedDeliveryDate}
                  onChange={e => changeHeader('requestedDeliveryDate', e.target.value)} /></Field>
              </>}
            </div>
            {order && <div className="doc-stack">
              <Field id="doc-ship" label="Shipping address"><textarea id="doc-ship" rows={2} maxLength={600} value={header.shippingAddress}
                placeholder={asText(customerFields?.shippingAddress) || 'Customer default'}
                onChange={e => changeHeader('shippingAddress', e.target.value)} /></Field>
              <label className="doc-check"><input type="checkbox" checked={allowPartial} onChange={e => { modify(); setAllowPartial(e.target.checked) }} />
                Allow partial invoicing</label>
            </div>}
            </details>
            {customerFields && !credit && <dl className="doc-customer-details">
              {[
                ['Email', asText(customerFields.email)],
                ['Contact number', asText(customerFields.mobile) || asText(customerFields.telephone)],
              ].filter(([, value]) => value).map(([label, value]) => <div key={label}><dt>{label}</dt><dd>{value}</dd></div>)}
              {billingAddress && <div className="doc-customer-address">
                <dt>Billing address</dt><dd>{billingAddress}</dd>
              </div>}
            </dl>}
            <div className="doc-fiscal-links">
              {menu.data?.definitions.some(definition => definition.key === 'customers' && definition.canWrite) &&
                <Link className="text-link" to={masterRoot + '/customers'} target="_blank" rel="noreferrer">Manage customers</Link>}
              {canManageCompany && <Link className="text-link" to={numberingPath} target="_blank" rel="noreferrer">Document numbering</Link>}
            </div>
            </Tabs.Content>
            <Tabs.Content value="fields" className="doc-entry-tabpanel doc-options-panel" data-document-tab="fields" forceMount>
              {menu.data && <div className="doc-actions">
                {dimensionSetup?.canWrite && <Dialog>
                  <DialogTrigger asChild><Button type="button" variant="light">Manage accounting dimensions</Button></DialogTrigger>
                  <DialogContent className="master-record-dialog" title="Accounting dimensions" description="Manage dimensions for this company.">
                    <Records base={master} menu={menu.data} definition={dimensionSetup} />
                  </DialogContent>
                </Dialog>}
                <AddCustomField base={master} menu={menu.data} recordTypes={[...new Set([documentCustomKind(type, false), documentCustomKind(type, true)])]} />
              </div>}
              <DocumentCustomFields id="doc-custom" type={type} line={false} values={custom}
                change={value => { modify(); setCustom(value) }} master={master} menu={menu.data} />
              {documentCustomDefinitions(menu.data, type, true).length > 0 && lines.map((line, index) => {
                return <fieldset className="doc-line" key={line.key}><legend>Line {index + 1}</legend>
                  <DocumentCustomFields id={'doc-line-fields-' + line.key} type={type} line values={line.custom}
                    change={custom => {
                      modify()
                      setLines(current => current.map(item => item.key === line.key ? { ...item, custom } : item))
                    }} master={master} menu={menu.data} />
                </fieldset>
              })}
            </Tabs.Content>
            {!order && <Tabs.Content value="delivery" className="doc-entry-tabpanel doc-options-panel" data-document-tab="delivery" forceMount>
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
            </Tabs.Content>}
            </Tabs.Root>
            <div className="doc-stack">
              <Field id="doc-remarks" label="Remarks"><textarea id="doc-remarks" className="control" rows={3}
                maxLength={1000} value={header.remarks} onChange={event => changeHeader('remarks', event.target.value)} /></Field>
              {credit && <Field id="doc-reason" label="Adjustment reason"><textarea id="doc-reason" className="control" rows={3}
                value={header.adjustmentReason} required maxLength={500} onChange={event => changeHeader('adjustmentReason', event.target.value)} /></Field>}
            </div>
          </div>
          <div className="doc-posting-bar">
            <div className="doc-posting-status" role="status">
              {busy === 'commit' ? 'Posting transaction…' : calculating ? 'Calculating totals…' : review ? <>
                <strong>{review.currency} {transactionNumber(review.totals.amountDue)}</strong>
                <span>{order ? 'Order total' : 'Net amount due'}</span>
                {!canPost(review) && (gridErrors.length ? <a className="text-link" href="#doc-line-errors" onClick={() => setTab('items')}>Review line items</a> :
                  options.canCommit && <a className="text-link" href="#doc-review-title">Review requirements</a>)}
              </> : <span>{gridErrors.length ? <a className="text-link" href="#doc-line-errors" onClick={() => setTab('items')}>Review line items</a> :
                error || calculationError ? <a className="text-link" href="#doc-review-title">Review requirements</a> :
                requireClass && !chosenClass ? 'Select a Class for this branch.' : credit ? 'Select an invoice and add lines to credit.' : 'Select a customer and enter at least one line.'}</span>}
            </div>
            <div className="doc-actions">
              {!order && <Button type="button" variant="light" disabled={!canReview} onClick={() => void preview('pdf')}>Preview PDF</Button>}
              {options.canCommit && <Button type="submit" disabled={!canReview || !!basisErrors.length || !!review && !canPost(review)}>
                <SaveIcon size={16} aria-hidden="true" /> {label}
              </Button>}
            </div>
          </div>
          {type === 'SalesInvoice' && pdf && !confirm && <Card className="workspace-card doc-panel">
            <h3>Uncommitted PDF preview</h3>
            <Suspense fallback={<LoadingState label="Loading PDF preview…" />}>
              <DocumentPdfPreview key={pdf} url={pdf} />
            </Suspense>
          </Card>}
          <aside className="doc-review" aria-labelledby="doc-review-title">
            <div className="doc-toolbar">
              <h2 id="doc-review-title">Transaction totals</h2>
              <Button type="button" variant="ghost" disabled={!canReview} onClick={() => {
                if (form.current?.reportValidity()) void preview('totals')
              }}><Calculator size={15} aria-hidden="true" /> Calculate totals</Button>
            </div>
            {(error || calculationError) && <ErrorState>{error || calculationError}</ErrorState>}
            {review && <div className="doc-stack">
              <h3>Calculated document totals</h3><p>{review.customerName} · {review.currency} · Due {review.dueDate} · Rate {transactionNumber(review.exchangeRate)}</p>
              {review.salePayment && <p>Payment method · {review.salePayment === 'Cash' ? 'Cash sales' : 'Charge sales'}</p>}
              <DocumentTotals totals={review.totals} currency={review.currency} />
              {review.permitBlock && <p className="doc-warning">{review.permitBlock}</p>}
              {!order && options.canCommit && review.issuanceAllowed === false &&
                <p className="doc-warning">This branch and transaction date need current issuance approval.</p>}
              {!review.seriesConfigured && <div className="doc-warning doc-stack">
                <p>This transaction needs an effective numbering series.</p>
                {canManageCompany
                  ? <Link className="text-link" to={numberingPath} target="_blank" rel="noreferrer">Open numbering in a new tab</Link>
                  : <p>Ask EMBM to set up document numbering.</p>}
                <Button type="button" variant="light" onClick={() => void preview('totals')}>Recheck numbering</Button>
              </div>}
              {!order && <p><strong>Recipient</strong> · {review.recipient ?? 'No authorized customer email'}</p>}
              {!order && !review.senderConfigured && <div className="doc-warning doc-stack">
                <p>{review.senderProvider === 'custom-smtp' ? 'Send a test from the company’s approved SMTP settings to verify this sender.'
                  : review.senderProvider && review.senderProvider !== 'platform'
                  ? 'This company’s sender settings are saved. Live provider authorization is pending.'
                  : options.development ? 'Save a platform sender for the trial mailbox.'
                    : 'Live sender authorization is pending.'}</p>
                {canManageCompany && <Link className="text-link" to="/portal/client/delivery" target="_blank" rel="noreferrer">Open sender settings in a new tab</Link>}
              </div>}
              {!order && !review.recipientReady && <p className="doc-warning">{review.recipient
                ? 'Choose an eligible customer email for this environment.'
                : 'Add an email under Master Data → Customers or select an authorized address in the Delivery tab.'}</p>}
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
        </fieldset>
      </form>
      {uncertain && <div className="doc-actions">
        <Button variant="light" disabled={!!busy} onClick={() => void recover().catch(() => setError('A committed result is not available yet.'))}>Check commitment result</Button>
        <Button disabled={!!busy} onClick={() => { if (attempted.current) void commit(attempted.current) }}>Retry same operation</Button>
      </div>}
    </Card>
    {type !== 'SalesInvoice' && pdf && !confirm && <Card className="workspace-card doc-panel">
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
    {discountPresetsOpen && menu.data && discountDefinition &&
      <DialogContent className="master-record-dialog" title="Discount presets"
        description={discountDefinition.canWrite
          ? 'Load a published preset, review its terms, and save it as a company discount group. Active groups can be selected in the Discount field.'
          : 'Ask a company administrator or accountant to set up a preset before using it on a transaction.'}>
        {discountDefinition.canWrite ?
          <MasterRecordPanel definition={discountDefinition} menu={menu.data} base={master} editing
            startEdit={() => {}} close={() => setDiscountPresetsOpen(false)} saved={async record => {
              await client.invalidateQueries({ queryKey: masterQueryKey(master) })
              setDiscountNotice(record.active ? 'Discount group saved. You can select it in the Discount field.'
                : 'Discount group saved as inactive. Activate it in Discount Groups before using it.')
              setDiscountPresetsOpen(false)
            }} /> :
          <ul>{discountPresets.map(choice => <li key={choice.id}>{choice.label}{choice.rate != null ? ' · ' + choice.rate + '%' : ''}</li>)}</ul>}
      </DialogContent>}
    {confirm && !order && <Dialog open onOpenChange={open => { if (!open) setConfirm(undefined) }}>
      <DialogContent title={'Review ' + label} description="This document will be permanently committed and cannot be edited or deleted.">
        <dl className="workspace-definitions">
          {[
            ['Document type', documentLabels[type]], ['Customer', confirm.customerName], ['Date', confirm.date],
            ['Calculated total', confirm.currency + ' ' + transactionNumber(confirm.totals.total)], ['Authorized recipient', confirm.recipient ?? '—'],
            ['PDF template', confirm.pdfTemplate?.name ?? '—'], ['Email template', confirm.emailTemplate?.name ?? '—'],
          ].map(([label, value]) => <div key={label}><dt>{label}</dt><dd>{value}</dd></div>)}
          {confirm.billingChargePhp === null
            ? <><div><dt>Available credits</dt><dd>{confirm.availableCredits}</dd></div>
              <div><dt>Credits to consume</dt><dd>{confirm.credits}</dd></div>
              <div><dt>Remaining credits</dt><dd>{confirm.remainingCredits}</dd></div></>
            : <div><dt>Pay as you go charge</dt><dd><Money amount={confirm.billingChargePhp} /></dd></div>}
        </dl>
        {error && <ErrorState>{error}</ErrorState>}
        {pdf && <Suspense fallback={<LoadingState label="Loading PDF preview…" />}>
          <DocumentPdfPreview key={pdf} url={pdf} />
        </Suspense>}
        <div className="doc-actions">
          {!pdf && <Button type="button" variant="ghost" disabled={!!busy} onClick={() => void preview('pdf')}>Preview PDF</Button>}
          <Button type="button" variant="light" onClick={() => setConfirm(undefined)}>Cancel</Button>
          <Button type="button" disabled={!!busy} onClick={() => void commit(confirm)}>Confirm Save &amp; Send</Button>
        </div>
      </DialogContent>
    </Dialog>}
  </div>
  </Dialog>
}

