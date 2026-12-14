import { useEffect, useState } from 'react'
import { Button, Card, Field, Input, Select } from './ui'
import { apiBlob, errorMessage } from '@/lib/account-api'
import { ErrorState } from './ui'
import type { DocumentType, EmailSample, EmailTemplate } from '@/lib/company-configuration'
import { variableLabel } from './template-variable-editor'

const emailTextFields = [
  ['brand', 'Branding text', 120], ['signature', 'Email signature', 500], ['footer', 'Email footer', 500],
] as const

export function EmailTemplateFields({ value, update, variables }: { value: EmailTemplate; update: (value: EmailTemplate) => void; variables: string[] }) {
  const [field, setField] = useState('')
  const [destination, setDestination] = useState<'subject' | 'body'>('body')
  return <>
    <Field id="template-subject" label="Email subject"><Input id="template-subject" required maxLength={160}
      value={value.subject} onChange={e => update({ ...value, subject: e.target.value })} /></Field>
    <Field id="template-body" label="Email body">
      <textarea id="template-body" className="control" rows={5} required maxLength={6000}
        value={value.body} onChange={e => update({ ...value, body: e.target.value })} />
    </Field>
    <details className="template-variables"><summary>Allowed variables</summary>
      <p>Insert a supported variable into the plain-text template.</p>
      <div className="form-grid">
        <Field id="email-variable" label="Dynamic field"><Select id="email-variable" value={field} onChange={event => setField(event.target.value)}>
          <option value="">Select a field</option>{variables.map(variable => <option value={variable} key={variable}>{variableLabel(variable)}</option>)}</Select></Field>
        <Field id="email-variable-target" label="Insert into"><Select id="email-variable-target" value={destination}
          onChange={event => setDestination(event.target.value as 'subject' | 'body')}><option value="body">Email body</option><option value="subject">Subject</option></Select></Field>
      </div>
      <Button variant="light" type="button" disabled={!field} onClick={() => update({ ...value, [destination]: value[destination] + '{{' + field + '}}' })}>Insert dynamic field</Button>
    </details>
    {emailTextFields.map(([key, label, maxLength]) => <Field id={'template-' + key} label={label} key={key}>
      <textarea className="control" id={'template-' + key} maxLength={maxLength} rows={2}
        value={value[key] ?? ''} onChange={e => update({ ...value, [key]: e.target.value })} />
    </Field>)}
    <label className="acknowledgement"><input type="checkbox" checked={value.includeConfiguredCopies}
      onChange={e => update({ ...value, includeConfiguredCopies: e.target.checked })} /> Include company-approved CC and BCC</label>
  </>
}

export function EmailSampleCard({ sample }: { sample: EmailSample }) {
  return <Card className="workspace-card"><h2>Email preview</h2>
    <p>Fictional recipient · {sample.recipient}</p>
    <p><strong>{sample.subject}</strong></p>
    {sample.brand && <p><strong>{sample.brand}</strong></p>}
    <div className="mail-preview-body">{sample.body}</div>
    {sample.signature && <p className="mail-preview-body">{sample.signature}</p>}
    {sample.footer && <p className="mail-preview-body">{sample.footer}</p>}
  </Card>
}

export function LayoutSampleCard({ type, base }: { type: DocumentType; base: string }) {
  const title = type === 'invoice' ? 'Sales Invoice' : 'Credit Memo'
  const path = base.replace(/\/configuration$/, '') + '/documents/template-preview/' + (type === 'invoice' ? 'SalesInvoice' : 'CreditMemo')
  return <Card className="workspace-card template-layout-card"><h2>{title}</h2>
    <p>Preview the shared layout with fictional data.</p>
    {type === 'invoice' ? <InvoiceFormatPreview path={path} /> :
      <PdfSample title={title} path={path} filename="credit-memo-template-preview.pdf" />}
  </Card>
}

const invoiceFormats = [
  ['B1', 'VAT Invoice'],
  ['B2', 'Non-VAT Invoice'],
  ['B3', 'VAT-Exempt Sales Invoice'],
  ['B4', 'Zero-Rated Sales Invoice'],
  ['B5', 'Mixed Non-VAT Sales Invoice'],
  ['B6', 'Payment Receipt · Reference'],
] as const
const annex = 'https://bir-cdn.bir.gov.ph/BIR/pdf/RMC%20No.%2077-2024%20Annex%20A1-B6.pdf'

export function InvoiceFormatPreview({ path, payload }: { path: string; payload?: object }) {
  const [variant, select] = useState<(typeof invoiceFormats)[number][0]>('B1')
  const title = invoiceFormats.find(([key]) => key === variant)![1]
  return <>
    <Field id="invoice-preview-format" label="Preview format">
      <Select id="invoice-preview-format" value={variant} onChange={event => select(event.target.value as typeof variant)}>
        {invoiceFormats.map(([key, name]) => <option key={key} value={key}>{key} · {name}</option>)}
      </Select>
    </Field>
    {variant === 'B6' ?
      <p>Payment receipts record collections separately from invoice issuance. <a className="text-link" href={annex + '#page=9'}
        target="_blank" rel="noreferrer">View the BIR payment receipt sample</a></p> :
      <PdfSample key={variant} title={title} path={payload ? path : path + '?variant=' + variant}
        payload={payload ? { ...payload, variant } : undefined} filename={'invoice-' + variant.toLowerCase() + '-preview.pdf'} />}
    <a className="text-link" href={annex} target="_blank" rel="noreferrer">BIR samples and required fields for VAT and Non-VAT invoices</a>
  </>
}

export function PdfSample({ title, path, payload, filename = 'invoice-template-preview.pdf' }: {
  title: string; path: string; payload?: unknown; filename?: string
}) {
  const [file, setFile] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  useEffect(() => () => { if (file) URL.revokeObjectURL(file) }, [file])

  async function renderSample() {
    setBusy(true); setError(''); setFile('')
    try {
      const result = await apiBlob(path, 'POST', payload)
      setFile(URL.createObjectURL(result))
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }

  return <>
    <div className="doc-actions"><Button type="button" variant="light" disabled={busy} onClick={() => void renderSample()}>Preview PDF</Button>
      {file && <>
        <a className="text-link" href={file} target="_blank" rel="noreferrer">Open sample PDF</a>
        <a className="text-link" href={file} download={filename}>Download sample PDF</a>
      </>}</div>
    {error && <ErrorState>{error}</ErrorState>}
    {file && <iframe className="doc-inline-preview" title={title + ' PDF preview'} src={file} />}
  </>
}
