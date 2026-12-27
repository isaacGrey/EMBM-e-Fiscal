import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { Badge, Button, Card, ErrorState, LoadingState, Table } from '@/components/ui'
import { api, errorMessage, manilaTimestamp } from '@/lib/account-api'
import { SyncJobPanel } from './accounting-sync'
import { DocumentReconciliationPanel } from './reconciliation'
import { documentLabels, documentPath, documentsRoot, statusName, transactionNumber, type DocumentDetail, type DocumentLine, type DocumentOptions, type DocumentSalesPresentation, type DocumentType } from '@/lib/document-api'

const totalsLabels = {
  grossSales: 'Gross sales', commercialDiscount: 'Commercial discounts', statutoryDiscount: 'Statutory discounts',
  vatableSales: 'VATable sales', vatExemptSales: 'VAT-exempt sales', zeroRatedSales: 'Zero-rated sales', nonVatSales: 'Non-VAT sales',
  netSales: 'Net sales before VAT', vat: 'Output VAT', total: 'Document total', incomeWithholding: 'Creditable withholding tax', vatWithholding: 'Withholding VAT',
  amountDue: 'Net amount due', rounding: 'Rounding already included',
}

const isNonzero = (value: string | undefined) => value !== undefined && /[1-9]/.test(value)

export function DocumentTotals({ totals, currency, salesPresentation }: {
  totals: Record<string, string>; currency: string; salesPresentation?: DocumentSalesPresentation
}) {
  const values: Record<string, string | undefined> = { ...totals, ...salesPresentation }
  const grossLabel = isNonzero(totals.vat) ? 'Gross sales (VAT inclusive)' : 'Gross sales before discounts'
  const labels: Record<string, string> = salesPresentation ? {
    grossSalesIncludingVat: grossLabel, commercialDiscount: totalsLabels.commercialDiscount,
    salesBeforeStatutoryDiscountExcludingVat: 'Sales before statutory discounts (excluding VAT)',
    statutoryDiscount: totalsLabels.statutoryDiscount,
    vatableSales: totalsLabels.vatableSales, vatExemptSales: totalsLabels.vatExemptSales, zeroRatedSales: totalsLabels.zeroRatedSales,
    nonVatSales: totalsLabels.nonVatSales, netSales: totalsLabels.netSales, vat: totalsLabels.vat, total: totalsLabels.total,
    incomeWithholding: totalsLabels.incomeWithholding, vatWithholding: totalsLabels.vatWithholding, amountDue: totalsLabels.amountDue,
    rounding: totalsLabels.rounding,
  } : totalsLabels
  const row = ([key, title]: [string, string]) => <div key={key} className={key === 'amountDue' ? 'doc-due' : undefined}>
    <dt>{title}</dt><dd className="doc-amount">{values[key] === undefined ? 'Unavailable' : currency + ' ' + transactionNumber(values[key])}</dd></div>
  const primary = ['grossSales', 'grossSalesIncludingVat', 'total', 'amountDue']
  return <div className="doc-summary">
    <dl className="workspace-definitions" aria-label="Financial totals">{Object.entries(labels)
      .filter(([key]) => key === 'salesBeforeStatutoryDiscountExcludingVat' ? isNonzero(totals.statutoryDiscount) :
        primary.includes(key) || key === 'netSales' && values[key] !== undefined || key !== 'rounding' && isNonzero(values[key])).map(row)}</dl>
    <details><summary>Full tax and rounding breakdown</summary>
      <dl className="workspace-definitions">{salesPresentation && row(['salesAfterCommercialDiscount', 'Sales after commercial discounts'])}
        {Object.entries(labels).filter(([key]) => key !== 'netSales' || values[key] !== undefined).map(row)}</dl>
      <p>Rounding records the difference from unrounded calculations. The document total already includes it.</p>
    </details>
  </div>
}

export function CalculationDetails({ lines, currency }: { lines: DocumentLine[]; currency: string }) {
  const fields = ['commercialDiscount', 'statutoryDiscount', 'vatableSales', 'vatExemptSales', 'zeroRatedSales',
    'nonVatSales', 'netSales', 'vat', 'incomeWithholding', 'vatWithholding', 'total'] as const
  return <details className="doc-calculation">
    <summary>Line calculation details</summary>
    {lines.map(line => {
      const terms = line.terms?.originalTerms ?? line.terms
      return <details key={line.id}>
        <summary>{line.position} · {line.itemCode} · {line.description}</summary>
        <dl className="workspace-definitions">
          <div><dt>Quantity and UOM</dt><dd>{transactionNumber(line.quantity)} {line.unitCode}</dd></div>
          <div><dt>Unit price</dt><dd>{currency} {transactionNumber(line.unitPrice)}</dd></div>
          <div><dt>Gross line sales</dt><dd>{currency} {transactionNumber(line.gross)}</dd></div>
          {terms?.classification && <div><dt>Tax classification</dt><dd>{statusName(terms.classification)}</dd></div>}
          {terms?.inclusive != null && <div><dt>Pricing treatment</dt><dd>{terms.inclusive ? 'VAT inclusive' : 'VAT exclusive'}</dd></div>}
          {terms?.rule && <div><dt>Tax rule</dt><dd>{terms.rule.code} · v{terms.rule.version}</dd></div>}
          {terms?.rule?.terms?.rounding && <div><dt>Rounding policy</dt><dd>{statusName(terms.rule.terms.rounding)}</dd></div>}
          {fields.filter(key => line[key] !== undefined).map(key => <div key={key}><dt>{totalsLabels[key]}</dt><dd>{currency} {transactionNumber(line[key])}</dd></div>)}
        </dl>
      </details>
    })}
  </details>
}

export function LineTable({ lines }: { lines: DocumentLine[] }) {
  const hasMemos = lines.some(line => line.terms?.memo)
  const dimensions = (line: DocumentLine) => line.terms?.extensions?.dimensions ?? line.terms?.extra?.dimensions ?? []
  const hasDimensions = lines.some(line => dimensions(line).length > 0)
  return <div className="doc-table doc-values-table" role="region" aria-label="Document line breakdown" tabIndex={0}>
    <Table><thead><tr>{['Item', 'Description', ...(hasMemos ? ['Memo'] : []), 'Quantity', 'Unit price', 'Gross sales', 'Discount', 'Net sales', 'VAT', 'CWT', 'Withholding VAT', 'Amount',
      ...(hasDimensions ? ['Accounting dimensions'] : [])].map(title => <th scope="col" key={title}>{title}</th>)}</tr></thead>
      <tbody>{lines.map(line => <tr key={line.id}><td>{line.itemCode}</td><td>{line.description}</td>{hasMemos && <td>{line.terms?.memo}</td>}<td>{transactionNumber(line.quantity)} {line.unitCode}</td>
        <td>{transactionNumber(line.unitPrice)}</td><td>{transactionNumber(line.gross)}</td>
        <td>{transactionNumber(line.commercialDiscount)}{isNonzero(line.statutoryDiscount) && ' + ' + transactionNumber(line.statutoryDiscount)}</td>
        {[line.netSales, line.vat, line.incomeWithholding, line.vatWithholding, line.total].map((value, index) => <td key={index}>{transactionNumber(value)}</td>)}
        {hasDimensions && <td>{dimensions(line).map(value => <div key={value.id}>{value.code} · {value.name}</div>)}</td>}</tr>)}</tbody>
    </Table>
  </div>
}

export function DocumentViewer({ base, type, id, options, readOnly }: { base: string; type: DocumentType; id: string; options: DocumentOptions; readOnly: boolean }) {
  const path = base + '/' + type + '/' + id
  const query = useQuery({ queryKey: ['fiscal-documents', base, 'detail', id], queryFn: () => api<DocumentDetail>(path), retry: false,
    refetchInterval: type === 'SalesOrder' ? false : 2500 })
  if (query.isPending) return <LoadingState label="Loading permanent record…" />
  if (query.isError) return <ErrorState>{errorMessage(query.error)}</ErrorState>
  const result = query.data
  const doc = result.document
  const details: [string, React.ReactNode][] = [
    ['Customer', doc.customerCode + ' · ' + doc.customerName], ['Document date', doc.date], ['Due date', result.dueDate], ['Currency', doc.currency],
    ['Exchange rate', transactionNumber(result.exchangeRate)], ['Branch', result.parties.branchCode + ' · ' + result.parties.branchName],
    ['Billing', doc.payAsYouGo ? 'Pay as you go' : doc.credits ? '1 credit consumed' : '0 credits'],
    ['PDF rendering', statusName(result.rendering)],
    ...(result.accountingConfirmed ? [['Accounting synchronization', statusName(result.accounting)] as [string, string]] : []),
    ['BIR reporting', statusName(result.regulator)],
  ]
  if (result.header.class) details.push(['Class', result.header.class.code + ' · ' + result.header.class.name])
  if (result.header.salePayment === 'Cash' || result.header.salePayment === 'Charge')
    details.push(['Payment method', result.header.salePayment === 'Cash' ? 'Cash sales' : 'Charge sales'])
  const external = result.header.externalSource as { account?: string; externalCompany?: string; recordId?: string;
    marketplace?: { mappingVersion: number; components: Record<string, number | boolean> } } | null
  const cwt = result.header.cwt as { atc: string; classification: string; rate: number; taxBase: number; reference: string } | undefined
  const marketplaceLabels: Record<string, string> = { productGross: 'Product gross', sellerFundedDiscount: 'Seller-funded discount',
    platformFundedVoucher: 'Platform-funded voucher', customerShipping: 'Customer-paid shipping', shippingSubsidy: 'Shipping subsidy',
    commission: 'Marketplace commission', serviceFee: 'Service fee', processingFee: 'Processing fee', settlementDeduction: 'Settlement deductions',
    refund: 'Refund', cancelled: 'Cancelled', settlement: 'Settlement amount' }
  const sourceNumber = typeof result.header.sourceNumber === 'string' ? result.header.sourceNumber : doc.externalOrderNumber
  return <div className="doc-stack">
    <Card className="workspace-card doc-panel">
      <div className="doc-toolbar"><div><h2>{doc.number}</h2><p>{documentLabels[type]}</p></div>
        <div className="doc-actions"><Badge tone="success">Committed · Read-only</Badge>
          {doc.developmentFixture && <Badge tone="warning">Development fixture</Badge>}</div></div>
      <div className="doc-actions">
        <Link className="text-link" to={documentsRoot + '/' + type + (readOnly ? '?view=report' : '')}>Back to register</Link>
        {result.file && <>
          <Button variant="light" asChild><a href={'/api' + path + '/pdf'} download>Download issued PDF</a></Button>
          <Button variant="light" asChild><a href={'/api' + path + '/pdf?inline=true'} target="_blank" rel="noreferrer">View or print PDF</a></Button>
        </>}
        {!readOnly && type === 'SalesInvoice' && options.canWrite && <Button variant="light" asChild><Link to={documentsRoot + '/CreditMemo/new?source=' + doc.id}>Create linked Credit Memo</Link></Button>}
        {!readOnly && type === 'SalesOrder' && options.canWrite && <Button variant="light" asChild><Link to={documentsRoot + '/SalesInvoice/new?source=' + doc.id}>Create invoice from order</Link></Button>}
      </div>
      <dl className="workspace-definitions">
        {details.map(([label, value]) => <div key={label}><dt>{label}</dt><dd>{value}</dd></div>)}
        {sourceNumber && <div><dt>Source reference</dt><dd>{sourceNumber}</dd></div>}
        {external?.externalCompany && <div><dt>Original external company or shop</dt><dd>{external.externalCompany}</dd></div>}
        {external?.account && <div><dt>Original external account</dt><dd>{external.account}</dd></div>}
        {external?.recordId && <div><dt>Original external record ID</dt><dd>{external.recordId}</dd></div>}
        {result.file && <div><dt>PDF SHA-256</dt><dd>{result.file.sha256}</dd></div>}
        {result.templates.pdf && <div><dt>PDF template</dt><dd>{result.templates.pdf.name} · v{result.templates.pdf.version}</dd></div>}
        {result.templates.email && <div><dt>Email template</dt><dd>{result.templates.email.name} · v{result.templates.email.version}</dd></div>}
      </dl>
      {cwt && <details><summary>Buyer-confirmed withholding</summary>
        <dl className="workspace-definitions">
          <div><dt>Alphanumeric Tax Code</dt><dd>{cwt.atc}</dd></div>
          <div><dt>Income-payment classification</dt><dd>{cwt.classification}</dd></div>
          <div><dt>Rate</dt><dd>{transactionNumber(String(cwt.rate))}%</dd></div>
          <div><dt>Tax base</dt><dd>{doc.currency} {transactionNumber(String(cwt.taxBase))}</dd></div>
          <div><dt>Buyer withholding reference</dt><dd>{cwt.reference}</dd></div>
        </dl>
      </details>}
      {!!result.related.length && <section className="doc-stack doc-related" aria-label="Related documents">
        <h3>Related documents</h3>
        <ul>{result.related.map(row => <li key={row.id}>
          <span>{documentLabels[row.type]}</span>
          <Link className="text-link" to={documentPath(row.type, row.id, readOnly)}>{row.number}</Link>
          <small>{row.date}</small>
        </li>)}</ul>
      </section>}
      <h3>Committed values</h3>
      <LineTable lines={result.lines} />
      <DocumentTotals totals={result.totals} currency={doc.currency} salesPresentation={result.salesPresentation} />
      {external?.marketplace && <details><summary>Marketplace financial evidence</summary>
        <p>Source mapping v{external.marketplace.mappingVersion}</p>
        <dl className="workspace-definitions">{Object.entries(marketplaceLabels).map(([key, label]) => {
          const value = external.marketplace?.components[key]
          return value == null ? null : <div key={key}><dt>{label}</dt><dd>{typeof value === 'boolean' ? value ? 'Yes' : 'No' :
            new Intl.NumberFormat('en-PH', { style: 'currency', currency: doc.currency }).format(value)}</dd></div>
        })}</dl>
      </details>}
    </Card>
    {!readOnly && result.accountingConfirmed && <SyncJobPanel base={base.replace(/\/documents$/, '/connect')} id={doc.id} />}
    {!readOnly && result.accountingConfirmed && <DocumentReconciliationPanel base={base.replace(/\/documents$/, '/connect/reconciliation')} id={doc.id} />}
    {type !== 'SalesOrder' && <Card className="workspace-card doc-panel">
      <h3>Transaction Log</h3>
      <p>Delivery status {statusName(result.electronicDelivery)}</p>
      {result.delivery.length ? <div className="doc-table" role="region" aria-label="Transaction log" tabIndex={0}>
        <Table><thead><tr>{['Date and time', 'Recipient', 'Status', 'Failure details'].map(title => <th scope="col" key={title}>{title}</th>)}</tr></thead>
          <tbody>{result.delivery.map(attempt => <tr key={attempt.id}>
            <td>{manilaTimestamp.format(new Date(attempt.at))}</td><td>{attempt.recipient}</td>
            <td>{statusName(attempt.status)}</td><td>{attempt.errorCategory ? statusName(attempt.errorCategory) : '—'}</td>
          </tr>)}</tbody>
        </Table>
      </div> : <p>No delivery attempts have been recorded.</p>}
    </Card>}
  </div>
}
