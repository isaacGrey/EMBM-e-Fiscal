import { useState, type FormEvent } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Tabs } from 'radix-ui'
import { useLocation } from 'react-router-dom'
import { InvoiceFormatPreview } from '@/components/company-template-fields'
import { TemplateVariableEditor } from '@/components/template-variable-editor'
import { Badge, Button, Card, ErrorState, Field, Input, LoadingState, Select } from '@/components/ui'
import { api, errorMessage, manilaTimestamp } from '@/lib/account-api'
import type { FiscalChoice } from '@/lib/master-data'
import { invoiceLogoSize, logoUploadLimit } from '@/lib/company-logo'
import './documents.css'

const path = '/vendor/fiscal-defaults'
const queryKey = ['vendor-fiscal-defaults']
const groups = [
  ['VAT', 'Value-added tax', 'Clients can load these choices into their company tax groups.'],
  ['WHT', 'Withholding tax', 'Clients see these references in their withholding setup. Eligibility and rates require company review.'],
  ['Discount', 'Discounts', 'Clients can load supported presets or review source references in their company discount groups.'],
] as const

type Defaults = {
  revision: number; publishedAt: string | null; choiceIds: string[]; choices: FiscalChoice[]
  invoicePaper: 'A4' | 'Letter'; invoiceVersion: number
  invoiceStyle: { font: string; fontSize: number; accentColor: string; marginMm: number; footer: string | null
    documentNote?: string | null; documentFooter?: string | null
    documentNotePosition?: 'before-items' | 'after-items'; documentFooterPosition?: 'before-permit' | 'after-permit' }
  invoiceFields: string[]
  customChoices: FiscalChoice[]
  referenceEdits: { id: string; label: string; note: string | null; rate?: number | null }[]
}

export function VendorFiscalDefaults() {
  const defaults = useQuery({ queryKey, queryFn: () => api<Defaults>(path), retry: false })
  if (defaults.isPending) return <LoadingState label="Loading fiscal defaults…" />
  if (defaults.isError) return <ErrorState>{errorMessage(defaults.error)}</ErrorState>
  return <DefaultsEditor published={defaults.data} />
}

function DefaultsEditor({ published }: { published: Defaults }) {
  const cache = useQueryClient()
  const { hash } = useLocation()
  const [draft, setDraft] = useState(published)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const dirty = draft.invoicePaper !== published.invoicePaper || draft.choiceIds.length !== published.choiceIds.length ||
    draft.choiceIds.some(id => !published.choiceIds.includes(id)) ||
    JSON.stringify(draft.invoiceStyle) !== JSON.stringify(published.invoiceStyle) ||
    JSON.stringify(draft.customChoices) !== JSON.stringify(published.customChoices) ||
    JSON.stringify(draft.referenceEdits) !== JSON.stringify(published.referenceEdits)

  async function reload() {
    setError(''); setNotice(''); setBusy(true)
    try {
      const fresh = await api<Defaults>(path)
      cache.setQueryData(queryKey, fresh)
      setDraft(fresh)
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }

  async function publish() {
    setError(''); setNotice(''); setBusy(true)
    try {
      const saved = await api<Defaults>(path, 'PUT', { expectedRevision: draft.revision, choiceIds: draft.choiceIds,
        invoicePaper: draft.invoicePaper, invoiceStyle: draft.invoiceStyle, customChoices: draft.customChoices, referenceEdits: draft.referenceEdits })
      cache.setQueryData(queryKey, saved)
      setDraft(saved)
      setNotice('Fiscal defaults published.')
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }

  function toggle(id: string, checked: boolean) {
    setDraft(current => ({ ...current, choiceIds: checked ? [...current.choiceIds, id] : current.choiceIds.filter(choice => choice !== id) }))
  }
  function style<K extends keyof Defaults['invoiceStyle']>(key: K, value: Defaults['invoiceStyle'][K]) {
    setDraft(current => ({ ...current, invoiceStyle: { ...current.invoiceStyle, [key]: value } }))
  }

  function saveChoice(choice: FiscalChoice, edit: boolean) {
    if (!choice.id.startsWith('custom-')) {
      const reference = { id: choice.id, label: choice.label, note: choice.note, rate: choice.id === 'commercial-5' ? choice.rate : null }
      setDraft(current => ({ ...current,
        choices: current.choices.map(item => item.id === choice.id ? choice : item),
        referenceEdits: [...(current.referenceEdits ?? []).filter(item => item.id !== choice.id), reference],
      }))
      return ''
    }
    if (!edit && draft.customChoices.some(item => item.id === choice.id)) return 'This classification code already exists.'
    setDraft(current => ({ ...current,
      customChoices: edit ? current.customChoices.map(item => item.id === choice.id ? choice : item) : [...current.customChoices, choice],
      choiceIds: edit ? current.choiceIds : [...current.choiceIds, choice.id],
    }))
    return ''
  }

  function removeChoice(choice: FiscalChoice) {
    setDraft(current => ({ ...current,
      customChoices: current.customChoices.filter(item => item.id !== choice.id),
      choiceIds: current.choiceIds.filter(id => id !== choice.id),
    }))
  }

  return <>
    <Card className="workspace-card vendor-fiscal-publish">
      <div><Badge tone="neutral">{published.revision ? 'Revision ' + published.revision : 'Built-in defaults'}</Badge>
        <p>{published.publishedAt ? 'Published ' + manilaTimestamp.format(new Date(published.publishedAt)) : 'The starter settings are active.'}</p></div>
      <div className="workspace-actions">
        <Button type="button" variant="light" disabled={busy} onClick={() => void reload()}>Reload published settings</Button>
        <Button type="button" disabled={!dirty || busy} onClick={() => void publish()}>Publish defaults</Button>
      </div>
      {error && <ErrorState>{error}</ErrorState>}
      {notice && <p role="status">{notice}</p>}
    </Card>
    <Tabs.Root key={hash} defaultValue={hash === '#invoice-template' ? 'template' : 'VAT'}>
      <Tabs.List className="doc-entry-tablist" aria-label="Fiscal defaults">
        {groups.map(([group, title]) => <Tabs.Trigger key={group} value={group}>{title}</Tabs.Trigger>)}
        <Tabs.Trigger value="template">Invoice template</Tabs.Trigger>
      </Tabs.List>
      <Tabs.Content value="template">
    <Card className="workspace-card vendor-invoice-default" id="invoice-template">
      <h2>Default Sales Invoice template</h2>
      <p>All companies use the shared invoice layout with their own business details and logo. Changes apply when a new invoice is committed.</p>
      <p>{logoUploadLimit} {invoiceLogoSize}</p>
      <div className="vendor-invoice-options">
        <Field id="vendor-invoice-paper" label="PDF paper size">
          <Select id="vendor-invoice-paper" value={draft.invoicePaper} disabled={busy} onChange={event => {
            const invoicePaper = event.target.value === 'Letter' ? 'Letter' : 'A4'
            setDraft(current => ({ ...current, invoicePaper }))
          }}>
            <option value="A4">A4</option><option value="Letter">Letter</option>
          </Select>
        </Field>
        <p>Current template version {published.invoiceVersion} · {published.invoicePaper}</p>
      </div>
      <fieldset className="form-grid onboarding-numbering" disabled={busy}><legend>Template appearance</legend>
        <Field id="invoice-style-font" label="Typeface"><Select id="invoice-style-font" value={draft.invoiceStyle.font}
          onChange={event => style('font', event.target.value)}>
          <option value="sans">Sans serif</option><option value="serif">Serif</option><option value="mono">Monospace</option>
        </Select></Field>
        <Field id="invoice-style-size" label="Text size"><Select id="invoice-style-size" value={draft.invoiceStyle.fontSize}
          onChange={event => style('fontSize', Number(event.target.value))}>
          {[9, 10, 11].map(size => <option key={size} value={size}>{size} pt</option>)}
        </Select></Field>
        <Field id="invoice-style-color" label="Accent color"><Input id="invoice-style-color" type="color" value={draft.invoiceStyle.accentColor}
          onChange={event => style('accentColor', event.target.value)} /></Field>
        <Field id="invoice-style-margin" label="Page margins"><Select id="invoice-style-margin" value={draft.invoiceStyle.marginMm}
          onChange={event => style('marginMm', Number(event.target.value))}>
          {[12, 15, 18, 21, 24].map(size => <option key={size} value={size}>{size} mm</option>)}
        </Select></Field>
        <Field id="invoice-style-footer" label="Print footer"><Input id="invoice-style-footer" maxLength={500} value={draft.invoiceStyle.footer ?? ''}
          onChange={event => style('footer', event.target.value || null)} /></Field>
      </fieldset>
      <fieldset className="workspace-form" disabled={busy}><legend>Invoice layout editor</legend>
        <InvoiceSectionPlacement notePosition={draft.invoiceStyle.documentNotePosition ?? 'before-items'}
          footerPosition={draft.invoiceStyle.documentFooterPosition ?? 'after-permit'}
          setNote={position => style('documentNotePosition', position)}
          setFooter={position => style('documentFooterPosition', position)} />
        <TemplateVariableEditor variables={published.invoiceFields} fields={[
          { id: 'vendor-invoice-note', label: 'Invoice note', value: draft.invoiceStyle.documentNote ?? '', rows: 2, limit: 240,
            change: value => style('documentNote', value || null) },
          { id: 'vendor-invoice-dynamic-footer', label: 'Additional invoice footer', value: draft.invoiceStyle.documentFooter ?? '', rows: 3, limit: 500,
            change: value => style('documentFooter', value || null) },
        ]} />
      </fieldset>
      <InvoiceFormatPreview key={draft.invoicePaper + JSON.stringify(draft.invoiceStyle)} path={path + '/invoice-preview'}
        payload={{ paper: draft.invoicePaper, style: draft.invoiceStyle }} />
    </Card>
      </Tabs.Content>
      {groups.map(([group, title, description]) => <Tabs.Content key={group} value={group}>
        <FiscalCategory group={group} title={title} description={description} busy={busy}
          choices={[...draft.choices.filter(choice => !choice.id.startsWith('custom-')), ...draft.customChoices]
            .filter(choice => choice.group === group)}
          selected={draft.choiceIds} atLimit={draft.customChoices.length >= 60}
          toggle={toggle} save={saveChoice} remove={removeChoice} />
      </Tabs.Content>)}
    </Tabs.Root>
  </>
}

const sectionDragType = 'application/x-efiscal-invoice-section'
type NotePosition = 'before-items' | 'after-items'
type FooterPosition = 'before-permit' | 'after-permit'

function InvoiceSectionPlacement({ notePosition, footerPosition, setNote, setFooter }: {
  notePosition: NotePosition; footerPosition: FooterPosition
  setNote: (position: NotePosition) => void; setFooter: (position: FooterPosition) => void
}) {
  const [dragged, setDragged] = useState<'note' | 'footer' | null>(null)
  function zone(section: 'note' | 'footer', label: string, occupied: boolean, move: () => void) {
    return <div className="vendor-invoice-drop" data-target={dragged === section && !occupied}
      onDragOver={event => { if (dragged === section) event.preventDefault() }}
      onDrop={event => {
        if (event.dataTransfer.getData(sectionDragType) !== section) return
        event.preventDefault()
        move()
        setDragged(null)
      }}>
      <span>{label}</span>
      {occupied && <Button variant="light" type="button" draggable
        onDragStart={event => { event.dataTransfer.setData(sectionDragType, section); setDragged(section) }}
        onDragEnd={() => setDragged(null)}>{section === 'note' ? 'Invoice note' : 'Additional footer'}</Button>}
    </div>
  }

  return <>
    <p>Drag the invoice note or additional footer to a new position, or choose a position below.</p>
    <div className="vendor-invoice-layout" aria-label="Invoice section placement" role="group">
      <div className="vendor-invoice-fixed">Logo, seller, and buyer</div>
      {zone('note', 'Above items', notePosition === 'before-items', () => setNote('before-items'))}
      <div className="vendor-invoice-fixed">Items</div>
      {zone('note', 'Below items', notePosition === 'after-items', () => setNote('after-items'))}
      <div className="vendor-invoice-fixed">Tax, totals, and buyer signature</div>
      {zone('footer', 'Above permit details', footerPosition === 'before-permit', () => setFooter('before-permit'))}
      <div className="vendor-invoice-fixed">Permit details</div>
      {zone('footer', 'Below permit details', footerPosition === 'after-permit', () => setFooter('after-permit'))}
    </div>
    <div className="form-grid">
      <Field id="invoice-note-position" label="Invoice note position">
        <Select id="invoice-note-position" value={notePosition} onChange={event => setNote(event.target.value as NotePosition)}>
          <option value="before-items">Above items</option><option value="after-items">Below items</option>
        </Select>
      </Field>
      <Field id="invoice-footer-position" label="Additional footer position">
        <Select id="invoice-footer-position" value={footerPosition} onChange={event => setFooter(event.target.value as FooterPosition)}>
          <option value="before-permit">Above permit details</option><option value="after-permit">Below permit details</option>
        </Select>
      </Field>
    </div>
  </>
}

function FiscalCategory({ group, title, description, choices, selected, atLimit, busy, toggle, save, remove }: {
  group: FiscalChoice['group']; title: string; description: string; choices: FiscalChoice[]; selected: string[]
  atLimit: boolean; busy: boolean; toggle: (id: string, checked: boolean) => void
  save: (choice: FiscalChoice, edit: boolean) => string; remove: (choice: FiscalChoice) => void
}) {
  const [editor, setEditor] = useState<FiscalChoice | 'new' | null>(null)
  const [notice, setNotice] = useState('')
  return <Card className="workspace-card">
    <div className="access-actions vendor-fiscal-heading">
      <h2>{title}</h2>
      <Button type="button" disabled={busy || atLimit || editor === 'new'} onClick={() => { setNotice(''); setEditor('new') }}>Add</Button>
    </div>
    <p>{description}</p>
    {editor && <ClassificationEditor key={editor === 'new' ? 'new' : editor.id} group={group} disabled={busy}
      choice={editor === 'new' ? undefined : editor} close={() => setEditor(null)}
      save={(choice, edit) => {
        const failure = save(choice, edit)
        if (!failure) {
          setEditor(null)
          setNotice(edit ? 'Classification updated in the draft.' : 'Classification added to the draft.')
        }
        return failure
      }} />}
    {notice && <p role="status">{notice} Publish defaults to share the changes with clients.</p>}
    <div className="vendor-fiscal-choices" role="group" aria-label={title}>
      {choices.map(choice => <div className="vendor-fiscal-choice" key={choice.id}>
        <div className="access-actions vendor-fiscal-heading">
          <label><input type="checkbox" disabled={busy} checked={selected.includes(choice.id)}
            onChange={event => toggle(choice.id, event.target.checked)} />{choice.label}{choice.rate != null ? ' · ' + choice.rate + '%' : ''}</label>
          <div className="access-actions">
            <Button type="button" variant="light" aria-label={'Edit ' + choice.label} disabled={busy}
              onClick={() => { setNotice(''); setEditor(choice) }}>Edit</Button>
            {choice.id.startsWith('custom-') && <Button type="button" variant="light" aria-label={'Delete ' + choice.label} disabled={busy} onClick={() => {
              if (!window.confirm('Delete ' + choice.label + ' from the draft defaults?')) return
              remove(choice)
              if (editor !== 'new' && editor?.id === choice.id) setEditor(null)
              setNotice('Classification deleted from the draft.')
            }}>Delete</Button>}
          </div>
        </div>
        {choice.note && <p>{choice.note}</p>}
        {choice.source && <a className="text-link" href={choice.source} target="_blank" rel="noreferrer"
          aria-label={'Official source for ' + choice.label}>Official source</a>}
      </div>)}
    </div>
  </Card>
}

const classifications = {
  VAT: [['VATable', 'VATable'], ['VATExempt', 'VAT-exempt'], ['ZeroRated', 'Zero-rated'], ['NonVAT', 'Non-VAT'], ['Other', 'Other tax classification']],
  WHT: [['CreditableWithholding', 'Creditable withholding'], ['WithholdingVAT', 'Withholding VAT']],
  Discount: [['Commercial', 'Commercial'], ['OtherStatutory', 'Statutory reference']],
}
const treatments = {
  VAT: [['Exclusive', 'VAT-exclusive'], ['Inclusive', 'VAT-inclusive']],
  WHT: [['NetSales', 'Net sales'], ['GrossTotal', 'Gross total']],
  Discount: [['Line', 'Item line'], ['Document', 'Entire document']],
}

function ClassificationEditor({ group, choice, disabled, save, close }: {
  group: FiscalChoice['group']; choice?: FiscalChoice; disabled: boolean
  save: (value: FiscalChoice, edit: boolean) => string; close: () => void
}) {
  const [error, setError] = useState('')
  const [classification, setClassification] = useState(choice?.classification ?? classifications[group][0][0])
  const vatFree = group === 'VAT' && classification !== 'VATable'
  const reference = choice !== undefined && !choice.id.startsWith('custom-')
  const commercial = choice?.id === 'commercial-5'
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const label = String(form.get('label')).trim()
    const note = String(form.get('note')).trim() || null
    const value = reference ? { ...choice, label, note, rate: commercial ? Number(form.get('rate')) : choice.rate } :
      { id: choice?.id ?? 'custom-' + String(form.get('code')).trim().toLowerCase(),
        group, label, classification, rate: vatFree ? 0 : Number(form.get('rate')),
        treatment: vatFree ? 'Exclusive' : String(form.get('treatment')), note, source: null }
    setError(save(value, !!choice))
  }
  return <div><h3>{choice ? 'Edit classification' : 'Add classification'}</h3>
    <form onSubmit={submit}><fieldset className="form-grid onboarding-numbering" disabled={disabled}>
      <Field id="new-fiscal-code" label="Classification code"><Input id="new-fiscal-code" name="code"
        defaultValue={reference ? choice.id : choice?.id.slice('custom-'.length)} readOnly={!!choice}
        pattern={choice ? undefined : '[A-Za-z0-9][A-Za-z0-9\\-]{0,23}'} required /></Field>
      <Field id="new-fiscal-label" label="Classification name"><Input id="new-fiscal-label" name="label" maxLength={100} defaultValue={choice?.label} required /></Field>
      {!reference && <Field id="new-fiscal-kind" label="Classification type"><Select id="new-fiscal-kind" value={classification}
        onChange={event => setClassification(event.target.value)}>
        {classifications[group].map(([value, label]) => <option value={value} key={value}>{label}</option>)}
      </Select></Field>}
      {(!reference || commercial) && <Field id="new-fiscal-rate" label="Rate (%)"><Input key={String(vatFree)} id="new-fiscal-rate" name="rate" type="number"
        min="0.0001" max="100" step="0.0001" defaultValue={commercial ? choice?.rate ?? 5 : vatFree ? 0 : choice?.rate || undefined}
        disabled={vatFree} required /></Field>}
      {!reference && <Field id="new-fiscal-treatment" label="Treatment"><Select key={String(vatFree)} id="new-fiscal-treatment" name="treatment"
        disabled={vatFree} defaultValue={vatFree ? 'Exclusive' : choice?.treatment ?? undefined}>
        {treatments[group].map(([value, label]) => <option value={value} key={value}>{label}</option>)}
      </Select></Field>}
      <Field id="new-fiscal-note" label="Applicability note"><Input id="new-fiscal-note" name="note" maxLength={240} defaultValue={choice?.note ?? ''} /></Field>
      <div className="access-actions"><Button type="submit">{choice ? 'Save classification' : 'Add classification'}</Button>
        <Button type="button" variant="light" onClick={close}>Cancel</Button></div>
    </fieldset></form>
    {error && <ErrorState>{error}</ErrorState>}
  </div>
}
