export const documentTypes = ['SalesInvoice', 'CreditMemo', 'SalesOrder'] as const
export type DocumentType = typeof documentTypes[number]
export const documentLabels: Record<DocumentType, string> = { SalesInvoice: 'Sales Invoice', CreditMemo: 'Credit Memo', SalesOrder: 'Sales Order' }
export const documentsRoot = '/portal/client/documents'

export type ShopeeRefundReview = {
  evidence: { shopId: string; orderId: string; returnId: string; amount: number }
  status: string; ready: boolean; invoiceId: string | null; invoiceNumber: string | null
  creditMemoId: string | null; message: string | null
  items?: { sku: string; quantity: number; amount: number | null }[] | null
}
export const documentPath = (type: DocumentType, id: string, readOnly = false) => documentsRoot + '/' + type + '/' + id + (readOnly ? '?view=report' : '')
export type Choice = { id: string; code: string; name: string }
export type TemplateChoice = { id: string | null; name: string; version: number }
export type CwtChoice = { id: string; label: string; rate: number | null; company?: boolean; atc?: string; classification?: string }
export type DocumentOptions = {
  canWrite: boolean; canCommit: boolean; canExport: boolean; canResend: boolean; canBuyCredits: boolean; development: boolean
  availableCredits: number | null; billingChargePhp: number | null; branches: (Choice & { requireClass: boolean })[]; currencies: Choice[]
  cwtChoices: CwtChoice[]
  templates: { id: string; name: string; kind: 'pdf' | 'email'; isDefault: boolean; currentVersion: number }[]
}
export type DocumentReceipt = {
  id: string; type: DocumentType; number: string; date: string; customerId: string; customerCode: string; customerName: string
  branchId: string; currency: string; total: string; amountDue: string; credits: number; committedAt: string
  developmentFixture: boolean; payAsYouGo: boolean; sourceDocumentId?: string; externalOrderNumber?: string
}
export type DocumentRegisterRow = { document: DocumentReceipt; sourceNumber?: string; rendering: string; electronicDelivery: string; accounting: string; regulator: string }
export type DocumentRegisterData = { items: DocumentRegisterRow[]; total: number; page: number; pageSize: number }
export type DocumentParty = { name: string; code: string; tin?: string; rdo?: string; registeredAddress?: string; billingAddress?: string; email?: string; contact?: string; vatStatus?: string; classification?: string }
export type DocumentLine = {
  id: string; position: number; itemId: string; itemCode: string; description: string; unitId: string; unitCode: string; quantity: string
  unitPrice: string; gross: string; commercialDiscount: string; statutoryDiscount: string; vatableSales: string
  vatExemptSales: string; zeroRatedSales: string; nonVatSales: string; vat: string; total: string
  incomeWithholding: string; vatWithholding: string
  netSales?: string
  terms: { originalTerms?: DocumentLine['terms']; classification?: string; inclusive?: boolean
    memo?: string | null
    extra?: { dimensions?: { id: string; code: string; name: string; category: string }[] }
    extensions?: { dimensions?: { id: string; code: string; name: string; category: string }[] }
    discounts?: { scope: string; rule: { code: string; name?: string; terms?: { method?: string; amount?: string; category?: string } } }[]
    rule?: { code: string; version: number; terms?: { rounding?: string } } } | null
}
export type DocumentSalesPresentation = {
  grossSalesIncludingVat: string; salesAfterCommercialDiscount: string; salesBeforeStatutoryDiscountExcludingVat: string
}
export type DocumentPreview = {
  confirmation: string; type: DocumentType; date: string; dueDate: string; currency: string; exchangeRate: string; precision: number
  customerId: string; customerName: string; customerCode: string; documentNumber: null; seriesConfigured: boolean; senderConfigured: boolean
  permitBlock: string | null; coveredCwtSales: string | null; issuanceAllowed?: boolean
  salePayment: 'Cash' | 'Charge' | null
  senderProvider: string | null; recipientReady: boolean
  totals: Record<string, string>; salesPresentation?: DocumentSalesPresentation; parties: { customer: DocumentParty; seller: DocumentParty }; lines: DocumentLine[]
  recipients: string[]; recipient: string | null; pdfTemplate?: TemplateChoice; emailTemplate?: TemplateChoice
  availableCredits: number | null; credits: number; remainingCredits: number | null; billingChargePhp: number | null
}
export type DeliveryAttempt = {
  id: string; jobId: string; attempt: number; status: string; recipient: string; providerReference?: string; attachmentSha256?: string
  errorCategory?: string; error?: string; at: string; retryAt?: string
}
export type DocumentDetail = {
  document: DocumentReceipt; totals: Record<string, string>; salesPresentation?: DocumentSalesPresentation; dueDate: string; precision: number; exchangeRate: string
  creditMemo?: { canCreate: boolean; fullyCredited: boolean } | null
  salesInvoice?: { canCreate: boolean; fullyInvoiced: boolean } | null
  parties: { seller: DocumentParty; customer: DocumentParty; branchCode: string; branchName: string }; header: Record<string, unknown> & { class?: Choice }
  numbering: Record<string, unknown>; templates: { pdf?: TemplateChoice; email?: TemplateChoice }; lines: DocumentLine[]
  rendering: string; electronicDelivery: string; accounting: string; accountingConfirmed: boolean; regulator: string; file?: { sha256: string; renderedAt: string }
  related: DocumentReceipt[]; delivery: DeliveryAttempt[]; audit: { actor: string; actorId?: string; action: string; at: string }[]
}
export type SourceLine = {
  id: string; itemId: string; itemCode: string; description: string; unitId: string; unitCode: string; remainingQuantity: string
  usedQuantity: string; usedAmount: string; remainingAmount: string; unitPrice: string; quantity: string
  taxGroupId?: string | null; lineDiscountIds?: string[] | null; eligibleForCredit?: boolean
  vatPricing?: string | null; vatCode?: string | null; discount?: string
  vatCodeSelection?: string | null; vatBasis?: string | null
  manualDiscount?: { method: 'Percentage' | 'Fixed'; value: string } | null
  incomeWithholding?: string; vatWithholding?: string
  whtRate?: number | null
}
export type DocumentSourceChoice = {
  id: string; number: string; date: string; reference?: string | null; currency: string; status: string
  total?: string | null; usedAmount?: string | null; remainingAmount?: string | null; provider?: string | null
  kind: 'Native' | 'ExternalOrder' | 'ExternalInvoice'
}
export type SourceDocument = { document: DocumentReceipt; class?: Choice; partialFulfillment: boolean; lines: SourceLine[]; reference?: string | null
  invoiceDefaults?: { creditableVatWithholding: boolean; paymentTermId: string | null; remarks: string | null;
    salesperson: string | null; purchaseOrderReference: string | null; externalReference: string | null } | null }
export type ExternalSource = {
  financialReview?: string | null;
  key: string; number: string; connector: string; account: string; customerId: string; currency?: string; branchId?: string
  marketplace?: { invoiceTotal: string; settlement: string; mappingVersion: number } | null
  lines: { key: string; itemId: string; unitId: string; quantity: string; remainingQuantity: string; remainingAmount?: string
    itemCode?: string; unitCode?: string; description?: string; unitPrice?: string | null; vatPricing?: string | null; vatCode?: string | null; discount?: string
    taxGroupId?: string | null; hasDiscount?: boolean | null }[]
}
export type EmailPreview = { subject: string; body: string; brand: string; signature: string; footer: string; recipient: string | null; preview: boolean }
export const procedureName = (type: DocumentType) => type === 'SalesOrder' ? 'Save' : 'Save & Send'
export const statusName = (value: string) => value === 'AcceptedByProvider' ? 'Accepted by email service' : value.replace(/([a-z])([A-Z])/g, '$1 $2')

export function decimalEntry(value: string) {
  if (!/^\d+(?:\.\d{0,2})?$/.test(value)) return value
  const [whole, fraction = ''] = value.split('.')
  return whole + '.' + fraction.padEnd(2, '0')
}

export function transactionNumber(value?: string) {
  if (value === undefined) return '—'
  const match = /^(-?)(\d+)(?:\.(\d+))?$/.exec(value)
  if (!match) return value
  const [, sign, whole, fraction = ''] = match
  const cents = BigInt(whole) * 100n + BigInt(fraction.padEnd(2, '0').slice(0, 2)) + (fraction[2] >= '5' ? 1n : 0n)
  return (cents ? sign : '') + (cents / 100n).toLocaleString('en-PH') + '.' + (cents % 100n).toString().padStart(2, '0')
}

