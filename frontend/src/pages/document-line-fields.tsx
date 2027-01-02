import { useState } from 'react'
import { ChevronDown, X } from 'lucide-react'
import { useQueries } from '@tanstack/react-query'
import { Button, Field, Input, Select } from '@/components/ui'
import { api } from '@/lib/account-api'
import { asList, asText, masterQueryKey, optionLabel, type MasterDetail, type MasterFields, type MasterMenu, type MasterValue } from '@/lib/master-data'
import { decimalEntry, transactionNumber, type DocumentLine, type DocumentType, type SourceLine } from '@/lib/document-api'
import { EditorField, Reference } from './master-fields'

export type Eligibility = { category: string; quantity: string; identityChecked: boolean; exclusiveUse: boolean; itemCovered: boolean; supportingEvidenceChecked: boolean; competingPromotion: boolean; programRequirementsChecked?: boolean; authorizedItemId?: string }
type ManualDiscount = { method: 'Percentage' | 'Fixed'; value: string }
export type LineDraft = {
  key: number; itemId: string; unitId: string; quantity: string; unitPrice: string; taxGroupId: string; vatCodeSelection?: string; vatBasis?: string; vatPricing?: string; discountGroupIds: string[] | null; whtRate?: string
  manualDiscount?: ManualDiscount | null
  sourceLineId: string; externalLineKey: string; adjustmentAmount: string; description: string; memo: string
  projectId: string; departmentId: string; locationId: string; accountId: string; custom: MasterFields; eligibility: Eligibility
}
export const blankLine = (key: number): LineDraft => ({ key, itemId: '', unitId: '', quantity: '1.00', unitPrice: '', taxGroupId: '',
  discountGroupIds: [], whtRate: '', sourceLineId: '', externalLineKey: '', adjustmentAmount: '', description: '', memo: '', projectId: '', departmentId: '',
  locationId: '', accountId: '', custom: {}, eligibility: { category: '', quantity: '', identityChecked: false, exclusiveUse: false,
    itemCovered: false, supportingEvidenceChecked: false, competingPromotion: false } })

export function documentCustomKind(type: DocumentType, line: boolean) {
  return ({ SalesOrder: 'sales-order', SalesInvoice: 'sales-invoice', CreditMemo: 'credit-memo' }[type]) + (line ? '-line' : '-header')
}

export function documentCustomDefinitions(menu: MasterMenu | undefined, type: DocumentType, line: boolean) {
  const kind = documentCustomKind(type, line)
  return menu?.customFields.filter(field => asList(field.data.recordTypes).some(value =>
    value === kind || type === 'SalesOrder' && value === 'sales-order')) ?? []
}

export function DocumentCustomFields({ id, type, line, values, change, master, menu }: {
  id: string; type: DocumentType; line: boolean; values: MasterFields; change: (values: MasterFields) => void; master: string; menu?: MasterMenu
}) {
  const kind = documentCustomKind(type, line)
  const definitions = documentCustomDefinitions(menu, type, line)
  if (!menu || !definitions.length) return null
  return <details><summary>{line ? 'Line custom fields' : 'Header custom fields'}</summary>
    <div className="doc-grid">{definitions.map(row => {
      const type = asText(row.data.valueType)
      const field = { key: row.code, label: row.name, type: type === 'Dropdown' ? 'choice' : type.toLowerCase(),
        required: row.data.required === true, choices: asList(row.data.values).map(asText), reference: asText(row.data.referenceType) || null,
        maxLength: Number(asText(row.data.maximumLength) || 240) }
      const fallback = asText(row.data.default)
      const value = values[row.code] ?? (type === 'Boolean' && fallback ? fallback.toLowerCase() === 'true' : fallback)
      return <EditorField key={row.code} field={field} id={id + '-' + row.code} value={value} base={master}
        menu={menu} kind={kind} change={(x: MasterValue) => change({ ...values, [row.code]: x })} />
    })}</div>
  </details>
}

export function DiscountSelections({ id, label, base, values, change, presets }: {
  id: string; label: string; base: string; values: string[]; change: (list: string[]) => void
  presets?: { value: string; label: string; description?: string; disabled?: boolean }[]
}) {
  return <div className="doc-stack">
    {values.map((value, index) => <div className="doc-grid" key={index}>
      <Reference base={base} kind="discount-groups" id={id + '-' + index} label={label + ' ' + (index + 1)} value={value}
        onChange={next => change(values.map((x, n) => n === index ? next : x))} extraOptions={presets} codeOnly required />
      <Button type="button" variant="light" onClick={() => change(values.filter((_, n) => n !== index))}>Remove discount {index + 1}</Button>
    </div>)}
    <div><Button type="button" variant="light" disabled={values.length >= 20}
      onClick={() => change([...values, ''])}>Add {label.toLowerCase()}</Button></div>
  </div>
}

export function DocumentLineFields({ line, index, type, master, menu, source, linked, canEditVatPricing, amountOnly, calculated, showCwt, fixedVatLocked, change, remove }: {
  line: LineDraft; index: number; type: DocumentType; master: string; menu?: MasterMenu; source?: SourceLine
  linked: boolean; canEditVatPricing: boolean; amountOnly: boolean; calculated?: DocumentLine; showCwt?: boolean; fixedVatLocked?: boolean
  change: (value: Partial<LineDraft>) => void; remove: () => void
}) {
  const id = 'document-line-' + line.key
  const credit = type === 'CreditMemo'
  const calculatedCode = ({ VATable: 'VAT', ZeroRated: 'ZRT', VATExempt: 'EXT', NonVAT: 'NVT' } as Record<string, string>)[calculated?.terms?.classification ?? '']
  const vatCode = line.vatCodeSelection || calculatedCode || source?.vatCode || ''
  const vatPricing = vatCode && vatCode !== 'VAT' ? 'Exclusive' : line.vatPricing ?? ''
  const discounts = line.discountGroupIds
  const multiple = discounts !== null && discounts.length > 1
  const presets = (menu?.lineDiscountPresets ?? []).map(preset => ({
    value: preset.transactionId ?? 'reference-' + preset.id,
    label: preset.code ?? preset.id.toUpperCase(),
    description: preset.label + (preset.rate != null ? ' · ' + preset.rate + '%' : '') +
      (preset.transactionId ? ' · Published default' : ' · Company setup required'),
    disabled: !preset.transactionId,
  }))
  const discountOptions = [{ value: 'regular', label: 'Regular Discount' }, { value: 'none', label: 'No Discount' },
    ...(multiple ? [{ value: 'multiple', label: 'Multiple discounts' }] : []),
    ...(discounts === null ? [{ value: 'configured', label: 'Configured discount' }] : []), ...presets]
  const statutoryPreset = menu?.lineDiscountPresets?.find(x => x.transactionId && discounts?.includes(x.transactionId) && x.eligibilityCategory)
  const selectedDiscounts = useQueries({ queries: (discounts ?? []).filter(value => /^[\da-f-]{36}$/i.test(value))
    .map(value => ({ queryKey: [...masterQueryKey(master), 'record', 'discount-groups', value],
      queryFn: () => api<MasterDetail>(master + '/discount-groups/' + value), retry: false })) })
  const needsEligibility = selectedDiscounts.some(({ data }) => {
    const category = asText(data?.record.data.category)
    return category && category !== 'Commercial'
  })
  const calculatedDiscount = (calculated?.terms?.originalTerms ?? calculated?.terms)?.discounts?.find(discount => discount.scope !== 'Document')?.rule
  const terms = calculatedDiscount?.terms
  const rate = statutoryPreset?.rate != null ? statutoryPreset.rate + '%'
    : terms?.amount != null ? terms.method === 'Percentage' ? terms.amount + '%' : transactionNumber(terms.amount)
    : discounts?.length === 0 && !credit ? '0%' : '—'
  function changeDiscounts(ids: string[] | null, manualDiscount: ManualDiscount | null = null) {
    const category = menu?.lineDiscountPresets?.find(x => x.transactionId && ids?.includes(x.transactionId) && x.eligibilityCategory)?.eligibilityCategory
    change({ discountGroupIds: ids, manualDiscount, ...(category && category !== statutoryPreset?.eligibilityCategory
      ? { eligibility: { ...blankLine(line.key).eligibility, category } }
      : !category && statutoryPreset ? { eligibility: blankLine(line.key).eligibility } : {}) })
  }
  function formatEntry(key: 'adjustmentAmount' | 'quantity' | 'unitPrice') {
    const value = decimalEntry(line[key])
    if (value !== line[key]) change({ [key]: value })
  }
  const [showDetails, setShowDetails] = useState(false)
  return <fieldset className="doc-line">
    <legend>Line {index + 1}</legend>
    <div className="doc-line-grid">
      <Button className="doc-remove-line" type="button" variant="ghost" aria-label={'Remove line ' + (index + 1)}
        title={'Remove line ' + (index + 1)} onClick={remove}><X aria-hidden="true" size={16} /></Button>
      <div className="doc-item-cell">
        {source ? <span className="doc-line-value" data-field-label="Item or service" title={source.description}>{source.itemCode} · {source.description}</span>
          : credit ? <span className="doc-line-value" data-field-label="Item or service">Original invoice line</span> :
          <Reference base={master} kind="items" id={id + '-item'} label={'Item for line ' + (index + 1)}
            value={line.itemId} emptyLabel="Select an item" onChange={itemId => change({ itemId, unitId: '', unitPrice: '', vatPricing: '', taxGroupId: '', vatCodeSelection: '', vatBasis: '',
              ...(statutoryPreset ? { eligibility: { ...blankLine(line.key).eligibility, category: statutoryPreset.eligibilityCategory! } } : {}) })} required disabled={linked} />}
      </div>
      {amountOnly ? <span className="doc-line-value" data-field-label="Quantity" aria-label="Quantity does not change">—</span> : <Field id={id + '-qty'} label="Quantity">
        <Input id={id + '-qty'} aria-label={'Quantity for line ' + (index + 1)} value={line.quantity} onChange={event => change({ quantity: event.target.value })}
          onBlur={() => formatEntry('quantity')} inputMode="decimal" required />
      </Field>}
      {credit ? <>
        <span className="doc-line-value" data-field-label="UOM">{source?.unitCode || calculated?.unitCode || '—'}</span>
        <span className="doc-line-value" data-field-label="Unit price">{transactionNumber(source?.unitPrice ?? calculated?.unitPrice)}</span>
        <span className="doc-line-value" data-field-label="Discount">{calculatedDiscount?.name ?? calculatedDiscount?.code ?? (Number(source?.discount) > 0 ? 'Original discount' : 'No Discount')}</span>
        <span className="doc-line-value" data-field-label="Discount rate or amount">{rate === '—' ? transactionNumber(source?.discount) : rate}</span>
        <span className="doc-line-value" data-field-label="VAT pricing">{source?.vatPricing ?? 'Original'}</span>
        <span className="doc-line-value" data-field-label="VAT code">{source?.vatCode === 'VAT' ? '12%' : source?.vatCode ?? 'Original'}</span>
        <span className="doc-line-value" data-field-label="WHT">{transactionNumber(calculated?.incomeWithholding ?? source?.incomeWithholding)}</span>
      </> : <>
        <Reference base={master} kind="units" id={id + '-unit'} label={'Unit for line ' + (index + 1)}
          value={line.unitId} onChange={unitId => change(linked ? { unitId, unitPrice: '' } : { unitId })} emptyLabel="Base unit" />
        <Field id={id + '-price'} label="Unit price">
          <Input id={id + '-price'} aria-label={'Unit price override for line ' + (index + 1)} value={line.unitPrice} onChange={event => change({ unitPrice: event.target.value })}
            onBlur={() => formatEntry('unitPrice')} inputMode="decimal" placeholder={calculated ? transactionNumber(calculated.unitPrice) : 'Default price'} />
        </Field>
        <Reference base={master} kind="discount-groups" id={id + '-quick-discount'} label={'Discount preset for line ' + (index + 1)}
          value={line.manualDiscount ? 'regular' : multiple ? 'multiple' : discounts === null ? 'configured' : discounts[0] ?? 'none'}
          disabled={fixedVatLocked} extraOptions={discountOptions} codeOnly required
          onChange={value => {
            if (value === 'multiple') return
            if (value === 'regular') changeDiscounts([], line.manualDiscount ?? { method: 'Percentage', value: '' })
            else changeDiscounts(value === 'configured' ? null : !value || value === 'none' ? [] : [value])
          }} />
        {line.manualDiscount ? <div className="doc-manual-discount" data-field-label="Discount rate or amount">
          <Input aria-label={'Discount rate for line ' + (index + 1)} value={line.manualDiscount.value} inputMode="decimal" required
            onChange={event => change({ manualDiscount: { method: line.manualDiscount!.method, value: event.target.value } })} />
          <Select aria-label={'Discount type for line ' + (index + 1)} value={line.manualDiscount.method}
            onChange={event => change({ manualDiscount: { method: event.target.value === 'Fixed' ? 'Fixed' : 'Percentage', value: line.manualDiscount!.value } })}>
            <option value="Percentage">%</option><option value="Fixed">Amount</option>
          </Select>
        </div> : <output aria-label={'Discount rate for line ' + (index + 1)} className="doc-line-value" data-field-label="Discount rate or amount">{rate}</output>}
        <Field id={id + '-vat-pricing'} label={'VAT pricing for line ' + (index + 1)}>
          <Select id={id + '-vat-pricing'} value={vatPricing} disabled={!canEditVatPricing || fixedVatLocked || vatCode !== 'VAT'}
            onChange={event => change({ vatPricing: event.target.value })}>
            <option value="">{calculated?.terms?.inclusive != null
              ? 'Default · ' + (calculated.terms.inclusive ? 'Inclusive' : 'Exclusive')
              : linked ? 'From source' : 'Use default'}</option>
            <option value="Exclusive">VAT exclusive</option>
            <option value="Inclusive">VAT inclusive</option>
          </Select>
        </Field>
        <Field id={id + '-tax'} label={'VAT code for line ' + (index + 1)}>
          <Select id={id + '-tax'} value={vatCode} disabled={fixedVatLocked}
            onChange={event => change({ vatCodeSelection: event.target.value, taxGroupId: '', vatBasis: '',
              ...(event.target.value !== 'VAT' && canEditVatPricing ? { vatPricing: 'Exclusive' } : {}) })}>
            <option value="" disabled>Select VAT code</option>
            {['VAT', 'ZRT', 'EXT', 'NVT'].map(code => <option key={code} value={code}>{code === 'VAT' ? '12%' : code}</option>)}
          </Select>
        </Field>
        <Field id={id + '-ewt'} label={'WHT for line ' + (index + 1)}>
          <Select id={id + '-ewt'} value={line.whtRate ?? ''} disabled={fixedVatLocked} onChange={event => change({ whtRate: event.target.value })}>
            <option value="">None</option>
            {['0.5', '1', '2', '5', '10', '15'].map(rate => <option key={rate} value={rate}>{rate}%</option>)}
          </Select>
        </Field>
      </>}
      {showCwt && <output className="doc-cwt-amount" data-field-label="CWHT" aria-label={'CWHT amount for line ' + (index + 1)}>{transactionNumber(calculated?.vatWithholding ?? source?.vatWithholding)}</output>}
      <div className="doc-line-total" data-field-label={amountOnly ? undefined : 'Amount'}>
        {amountOnly ? <Field id={id + '-amount'} label={'Credit amount for line ' + (index + 1)}>
          <Input id={id + '-amount'} value={line.adjustmentAmount} onChange={event => change({ adjustmentAmount: event.target.value })}
            onBlur={() => formatEntry('adjustmentAmount')} inputMode="decimal" placeholder={source ? transactionNumber(source.remainingAmount) : ''} required />
        </Field> : <output aria-label={'Amount for line ' + (index + 1)}>{calculated ? transactionNumber(calculated.total) : '—'}</output>}
      </div>
      <Button className="doc-line-detail-toggle" type="button" variant="light" aria-expanded={showDetails}
        aria-controls={id + '-details'} onClick={() => setShowDetails(open => !open)}>
        Memo and accounting dimensions <ChevronDown aria-hidden="true" size={16} />
      </Button>
      <div className="doc-line-optional" id={id + '-details'} data-expanded={showDetails}>
        <Field id={id + '-memo'} label={'Memo for line ' + (index + 1)}>
          <Input id={id + '-memo'} value={line.memo} onChange={event => change({ memo: event.target.value })} maxLength={600} placeholder="Optional memo" />
        </Field>
        <LineDimensions line={line} index={index} master={master} change={change} />
      </div>
    </div>
    {source && <span className="doc-note">{transactionNumber(source.remainingQuantity)} {source.unitCode} remaining
      {credit && ' · ' + transactionNumber(source.remainingAmount) + ' creditable'}</span>}
    {!credit && !fixedVatLocked && multiple && discounts && <DiscountSelections base={master} id={id + '-discount'}
      label="Line discount" values={discounts} change={changeDiscounts} presets={presets} />}
    {!credit && !fixedVatLocked && !statutoryPreset &&
      (line.eligibility.category || ['ZRT', 'EXT'].includes(line.vatCodeSelection || calculatedCode) || needsEligibility ||
        discounts === null && !!line.itemId) &&
      <details className="doc-line-evidence"><summary>Eligibility evidence</summary>
        <Proof id={id} proof={line.eligibility} change={eligibility => change({ eligibility })} />
      </details>}
    {!credit && ['ZRT', 'EXT'].includes(line.vatCodeSelection ?? '') && !fixedVatLocked &&
      <div className="doc-vat-basis"><Field id={id + '-vat-basis'} label={line.vatCodeSelection === 'ZRT' ? 'Zero-rating basis' : 'VAT exemption basis'}>
        <Input id={id + '-vat-basis'} value={line.vatBasis ?? ''} maxLength={600}
          onChange={event => change({ vatBasis: event.target.value })} />
      </Field></div>}
  </fieldset>
}

function LineDimensions({ line, index, master, change }: { line: LineDraft; index: number; master: string; change: (values: Partial<LineDraft>) => void }) {
  return <>
    {([['projectId', 'Project'], ['departmentId', 'Department'], ['locationId', 'Location']] as const).map(([key, label]) =>
      <Reference key={key} base={master} kind="dimensions" dimensionType={label} id={'dimension-' + line.key + '-' + key}
        label={label + ' for line ' + (index + 1)} value={line[key]} onChange={value => change({ [key]: value })} emptyLabel="None" />)}
    <Reference base={master} kind="accounts" id={'dimension-' + line.key + '-account'} label={'Accounting account for line ' + (index + 1)}
      value={line.accountId} onChange={accountId => change({ accountId })} emptyLabel="None" />
  </>
}

function Proof({ id, proof, change }: { id: string; proof: Eligibility; change: (value: Eligibility) => void }) {
  const key = id + '-eligibility'
  const programs: Record<string, string> = {
    AthleteCoach: 'Confirmed the Philippine National Sports Team ID and booklet and the covered purchase.',
    MedalOfValor: 'Confirmed the awardee or qualifying dependent and the covered purchase.',
    SoloParent: 'Confirmed the Solo Parent ID and booklet, annual income below PHP 250,000, child age six or under, qualified seller and covered goods.',
  }
  const choices = ['SeniorCitizen', 'PWD', ...Object.keys(programs), 'CoveredPublication', 'DirectExport']
  const special = ['SeniorCitizen', 'PWD', ...Object.keys(programs)].includes(proof.category)
  const flags = [
    ['identityChecked', 'Checked customer eligibility and identity'],
    ['exclusiveUse', 'Confirmed personal and exclusive use'],
    ['itemCovered', 'Confirmed the item is covered'],
    ['supportingEvidenceChecked', 'Checked supporting evidence'],
    ['competingPromotion', 'A competing promotion is available'],
  ] as const
  return <div className="doc-stack">
    <Field id={key} label="Eligibility scenario"><Select id={key} value={proof.category} onChange={e => change({ ...proof, category: e.target.value, programRequirementsChecked: false })}>
      <option value="">Select if applicable</option>{choices.map(x => <option key={x} value={x}>{optionLabel(x)}</option>)}
    </Select></Field>
    {proof.category && <>
      {special && <Field id={key + '-quantity'} label="Eligible quantity"><Input id={key + '-quantity'} value={proof.quantity} inputMode="decimal"
        placeholder="Entire line" onChange={e => change({ ...proof, quantity: e.target.value })} /></Field>}
      {programs[proof.category] && <label className="doc-check"><input type="checkbox" checked={!!proof.programRequirementsChecked}
        onChange={event => change({ ...proof, programRequirementsChecked: event.target.checked })} />{programs[proof.category]}</label>}
      {flags.filter(([flag]) => special || ['itemCovered', 'supportingEvidenceChecked'].includes(flag)).map(([flag, label]) =>
        <label className="doc-check" key={flag}><input type="checkbox" checked={proof[flag]} onChange={e => change({ ...proof, [flag]: e.target.checked })} />{label}</label>)}
    </>}
  </div>
}

