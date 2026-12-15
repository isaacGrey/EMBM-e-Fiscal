import { Trash2 } from 'lucide-react'
import { Button, Field, Input, Select } from '@/components/ui'
import { asList, asText, optionLabel, type MasterFields, type MasterMenu, type MasterValue } from '@/lib/master-data'
import { decimalEntry, transactionNumber, type DocumentLine, type DocumentType, type SourceLine } from '@/lib/document-api'
import { EditorField, Reference } from './master-fields'

export type Eligibility = { category: string; quantity: string; identityChecked: boolean; exclusiveUse: boolean; itemCovered: boolean; supportingEvidenceChecked: boolean; competingPromotion: boolean; programRequirementsChecked?: boolean; authorizedItemId?: string }
export type LineDraft = {
  key: number; itemId: string; unitId: string; quantity: string; unitPrice: string; taxGroupId: string; vatCodeSelection?: string; vatBasis?: string; vatPricing?: string; discountGroupIds: string[] | null; whtRate?: string
  sourceLineId: string; externalLineKey: string; adjustmentAmount: string; description: string
  projectId: string; departmentId: string; locationId: string; accountId: string; custom: MasterFields; eligibility: Eligibility
}
export const blankLine = (key: number): LineDraft => ({ key, itemId: '', unitId: '', quantity: '1.00', unitPrice: '', taxGroupId: '',
  discountGroupIds: null, whtRate: '', sourceLineId: '', externalLineKey: '', adjustmentAmount: '', description: '', projectId: '', departmentId: '',
  locationId: '', accountId: '', custom: {}, eligibility: { category: '', quantity: '', identityChecked: false, exclusiveUse: false,
    itemCovered: false, supportingEvidenceChecked: false, competingPromotion: false } })

export function documentCustomKind(type: DocumentType, line: boolean) {
  if (type === 'SalesOrder') return 'sales-order'
  return (type === 'SalesInvoice' ? 'sales-invoice' : 'credit-memo') + (line ? '-line' : '-header')
}

export function DocumentCustomFields({ id, type, line, values, change, master, menu }: {
  id: string; type: DocumentType; line: boolean; values: MasterFields; change: (values: MasterFields) => void; master: string; menu?: MasterMenu
}) {
  const kind = documentCustomKind(type, line)
  const definitions = menu?.customFields.filter(field => asList(field.data.recordTypes).includes(kind)) ?? []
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

export function DocumentLineFields({ line, index, type, master, menu, source, linked, amountOnly, calculated, showCwt, fixedVatLocked, change, remove, insert }: {
  line: LineDraft; index: number; type: DocumentType; master: string; menu?: MasterMenu; source?: SourceLine
  linked: boolean; amountOnly: boolean; calculated?: DocumentLine; showCwt?: boolean; fixedVatLocked?: boolean; change: (value: Partial<LineDraft>) => void; remove?: () => void; insert?: () => void
}) {
  const id = 'document-line-' + line.key
  const credit = type === 'CreditMemo'
  const fixedVat = type === 'SalesInvoice'
  const vatCode = line.vatCodeSelection || ({ VATable: 'VAT', ZeroRated: 'ZRT', VATExempt: 'EXT', NonVAT: 'NVT' } as Record<string, string>)[calculated?.terms?.classification ?? ''] || ''
  const discounts = line.discountGroupIds
  const multiple = discounts !== null && discounts.length > 1
  const presets = (menu?.lineDiscountPresets ?? []).map(preset => ({
    value: preset.transactionId ?? 'reference-' + preset.id,
    label: preset.code ?? preset.id.toUpperCase(),
    description: preset.label + (preset.rate != null ? ' · ' + preset.rate + '%' : '') +
      (preset.transactionId ? ' · Published default' : ' · Company setup required'),
    disabled: !preset.transactionId,
  }))
  const discountOptions = [{ value: 'none', label: 'No discount' }, ...(multiple ? [{ value: 'multiple', label: 'Multiple discounts' }] : []), ...presets]
  const statutoryPreset = menu?.lineDiscountPresets?.find(x => x.transactionId && discounts?.includes(x.transactionId) && x.eligibilityCategory)
  function changeDiscounts(ids: string[] | null) {
    const category = menu?.lineDiscountPresets?.find(x => x.transactionId && ids?.includes(x.transactionId) && x.eligibilityCategory)?.eligibilityCategory
    change({ discountGroupIds: ids, ...(category && category !== statutoryPreset?.eligibilityCategory
      ? { eligibility: { ...blankLine(line.key).eligibility, category } }
      : !category && statutoryPreset ? { eligibility: blankLine(line.key).eligibility } : {}) })
  }
  function formatEntry(key: 'adjustmentAmount' | 'quantity' | 'unitPrice') {
    const value = decimalEntry(line[key])
    if (value !== line[key]) change({ [key]: value })
  }
  return <fieldset className="doc-line">
    <legend>Line {index + 1}</legend>
    <div className="doc-line-grid">
      <div className="doc-item-cell">
        {source ? <span className="doc-line-value" title={source.description}>{source.itemCode} · {source.description}</span>
          : credit ? <span className="doc-line-value">Original invoice line</span> :
          <Reference base={master} kind="items" id={id + '-item'} label={'Item for line ' + (index + 1)}
            value={line.itemId} onChange={itemId => change({ itemId, unitId: '', vatPricing: '', ...(fixedVat ? { taxGroupId: '', vatCodeSelection: '', vatBasis: '' } : {}),
              ...(statutoryPreset ? { eligibility: { ...blankLine(line.key).eligibility, category: statutoryPreset.eligibilityCategory! } } : {}) })} required disabled={linked} />}
      </div>
      {amountOnly ? <span className="doc-line-value" aria-label="Quantity does not change">—</span> : <Field id={id + '-qty'} label="Quantity">
        <Input id={id + '-qty'} aria-label={'Quantity for line ' + (index + 1)} value={line.quantity} onChange={event => change({ quantity: event.target.value })}
          onBlur={() => formatEntry('quantity')} inputMode="decimal" required />
      </Field>}
      {credit ? <>
        <span className="doc-line-value">{source?.unitCode || calculated?.unitCode || '—'}</span>
        <span className="doc-line-value">{transactionNumber(source?.unitPrice ?? calculated?.unitPrice)}</span>
        <span className="doc-line-value">{transactionNumber(source?.discount ?? calculated?.commercialDiscount)}</span>
        <span className="doc-line-value">{source?.vatPricing ?? 'Original'}</span>
        <span className="doc-line-value">{source?.vatCode ?? 'Original'}</span>
        <span className="doc-line-value">Original</span>
      </> : <>
        <Reference base={master} kind="units" id={id + '-unit'} label={'Unit for line ' + (index + 1)}
          value={line.unitId} onChange={unitId => change(linked ? { unitId, unitPrice: '' } : { unitId })} emptyLabel="Base unit" />
        <Field id={id + '-price'} label="Unit price">
          <Input id={id + '-price'} aria-label={'Unit price override for line ' + (index + 1)} value={line.unitPrice} onChange={event => change({ unitPrice: event.target.value })}
            onBlur={() => formatEntry('unitPrice')} inputMode="decimal" placeholder={calculated ? transactionNumber(calculated.unitPrice) : 'Default price'} />
        </Field>
        <Reference base={master} kind="discount-groups" id={id + '-quick-discount'} label={'Discount for line ' + (index + 1)}
          value={multiple ? 'multiple' : discounts === null ? '' : discounts[0] ?? 'none'} disabled={multiple}
          extraOptions={discountOptions} emptyLabel="Default discount" codeOnly
          onChange={value => changeDiscounts(!value ? null : value === 'none' ? [] : [value])} />
        <Field id={id + '-vat-pricing'} label={'VAT pricing for line ' + (index + 1)}>
          <Select id={id + '-vat-pricing'} value={line.vatPricing ?? ''} disabled={linked}
            onChange={event => change({ vatPricing: event.target.value })}>
            <option value="">{calculated?.terms?.inclusive != null
              ? 'Default · ' + (calculated.terms.inclusive ? 'Inclusive' : 'Exclusive')
              : linked ? 'From source' : 'Use default'}</option>
            <option value="Exclusive">VAT exclusive</option>
            <option value="Inclusive" disabled={fixedVat && !!vatCode && vatCode !== 'VAT'}>VAT inclusive</option>
          </Select>
        </Field>
        {fixedVat ? <Field id={id + '-tax'} label={'VAT code for line ' + (index + 1)}>
          <Select id={id + '-tax'} value={vatCode} disabled={fixedVatLocked}
            onChange={event => change({ vatCodeSelection: event.target.value, taxGroupId: '', vatBasis: '',
              ...(event.target.value !== 'VAT' && !linked ? { vatPricing: 'Exclusive' } : {}) })}>
            <option value="" disabled>Select VAT code</option>
            {['VAT', 'ZRT', 'EXT', 'NVT'].map(code => <option key={code} value={code}>{code}</option>)}
          </Select>
        </Field> : <Reference base={master} kind="tax-groups" id={id + '-tax'} label={'VAT code for line ' + (index + 1)}
          value={line.taxGroupId} onChange={taxGroupId => change({ taxGroupId })} emptyLabel="Default VAT code" vatPrefix />}
        {type === 'SalesInvoice' ? <Field id={id + '-ewt'} label={'WHT for line ' + (index + 1)}>
          <Select id={id + '-ewt'} value={line.whtRate ?? ''} onChange={event => change({ whtRate: event.target.value })}>
            <option value="">None</option>
            {['0.5', '1', '2', '5', '10', '15'].map(rate => <option key={rate} value={rate}>{rate}%</option>)}
          </Select>
        </Field> : <span className="doc-line-value">At invoicing</span>}
      </>}
      {showCwt && <output className="doc-cwt-amount" aria-label={'CWT amount for line ' + (index + 1)}>{calculated ? transactionNumber(calculated.vatWithholding) : '—'}</output>}
      <div className="doc-line-total">
        {amountOnly ? <Field id={id + '-amount'} label={'Credit amount for line ' + (index + 1)}>
          <Input id={id + '-amount'} value={line.adjustmentAmount} onChange={event => change({ adjustmentAmount: event.target.value })}
            onBlur={() => formatEntry('adjustmentAmount')} inputMode="decimal" placeholder={source ? transactionNumber(source.remainingAmount) : ''} required />
        </Field> : <output aria-label={'Amount for line ' + (index + 1)}>{calculated ? transactionNumber(calculated.total) : '—'}</output>}
        {remove && <Button className="doc-remove-line" type="button" variant="ghost" aria-label={'Remove line ' + (index + 1)}
          title={'Remove line ' + (index + 1)} onClick={remove}><Trash2 aria-hidden="true" size={15} /></Button>}
      </div>
    </div>
    <details className="doc-line-options"><summary>Line options</summary>
      <div className="doc-stack">
        {source && <span>{transactionNumber(source.remainingQuantity)} {source.unitCode} remaining
          {credit && ' · ' + transactionNumber(source.remainingAmount) + ' creditable'}</span>}
        {calculated && <dl className="doc-line-amounts" aria-label={'Calculated amounts for line ' + (index + 1)}>
          {[
            ['Gross sales', calculated.gross], ['Discount', calculated.commercialDiscount],
            ['Statutory discount', calculated.statutoryDiscount], ['Net sales', calculated.netSales],
            [calculated.terms?.inclusive ? 'Embedded VAT' : 'VAT', calculated.vat],
            ['WHT', calculated.incomeWithholding], ['Withholding VAT', calculated.vatWithholding],
          ].map(([label, value]) => <div key={label}><dt>{label}</dt><dd>{transactionNumber(value)}</dd></div>)}
        </dl>}
        {!credit && <>
          {fixedVat && ['ZRT', 'EXT'].includes(line.vatCodeSelection ?? '') && <Field id={id + '-vat-basis'} label={line.vatCodeSelection === 'ZRT' ? 'Zero-rating basis' : 'VAT exemption basis'}>
            <Input id={id + '-vat-basis'} value={line.vatBasis ?? ''} maxLength={600}
              onChange={event => change({ vatBasis: event.target.value })} />
          </Field>}
          <div className="doc-grid">
            <Field id={id + '-description'} label={'Description for line ' + (index + 1)}>
              <Input id={id + '-description'} value={line.description} onChange={event => change({ description: event.target.value })} maxLength={600} />
            </Field>
          </div>
          {!statutoryPreset && <><label className="doc-check"><input type="checkbox" checked={line.discountGroupIds === null}
            onChange={e => changeDiscounts(e.target.checked ? null : [])} /> Use the default line discount</label>
          {line.discountGroupIds && <DiscountSelections base={master} id={id + '-discount'} label="Line discount" values={line.discountGroupIds}
            change={changeDiscounts} presets={presets} />}
          <details><summary>Statutory eligibility</summary>
            <Proof id={id} proof={line.eligibility} change={eligibility => change({ eligibility })} />
          </details></>}
        </>}
        <details><summary>Accounting dimensions</summary>
          <div className="doc-grid">{(['projectId', 'departmentId', 'locationId', 'accountId'] as const).map((key, index) =>
            <Reference key={key} base={master} kind={key === 'accountId' ? 'accounts' : 'dimensions'} id={id + '-' + key}
              label={['Project', 'Department', 'Location', 'Accounting account'][index]} value={line[key]} onChange={value => change({ [key]: value })} />)}</div>
        </details>
        <DocumentCustomFields id={id + '-custom'} type={type} line values={line.custom} change={custom => change({ custom })} master={master} menu={menu} />
        {insert && <Button type="button" variant="light" onClick={insert}>Insert after line {index + 1}</Button>}
      </div>
    </details>
  </fieldset>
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

