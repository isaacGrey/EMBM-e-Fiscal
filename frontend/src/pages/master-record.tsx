import { useState, type FormEvent } from 'react'
import { Button, ErrorState, Field, Input, Select, Table } from '@/components/ui'
import { api, ApiError, errorMessage, manilaDate, manilaTimestamp } from '@/lib/account-api'
import { asList, asObject, asText, optionLabel, type AuditRow, type MasterDefinition, type MasterField, type MasterFields, type MasterMenu, type MasterRow, type MasterValue } from '@/lib/master-data'
import { EditorField } from './master-fields'

const addressKeys = ['registeredAddress', 'billingAddress', 'shippingAddress']

export function MasterRecordPanel({ initial, initialValues, allowedRecordTypes, definition, menu, base, history = [], editing, close, saved, startEdit }: {
  initial?: MasterRow; definition: MasterDefinition; menu: MasterMenu; base: string; history?: AuditRow[]
  initialValues?: MasterFields; allowedRecordTypes?: string[]
  editing: boolean; close: () => void; saved: (record: MasterRow, message: string) => Promise<void>; startEdit: () => void
}) {
  const [code, setCode] = useState(initial?.code ?? '')
  const [name, setName] = useState(initial?.name ?? '')
  const [active, setActive] = useState(initial?.active ?? true)
  const [values, setValues] = useState<MasterFields>(initial?.data ?? initialValues ?? (definition.fields.some(x => x.key === 'effectiveFrom') ? { effectiveFrom: manilaDate() } : {}))
  const [sameAddress, setSameAddress] = useState<Record<string, boolean>>({})
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [errors, setErrors] = useState<Record<string, string[]>>({})
  const [discountPreset, setDiscountPreset] = useState('')
  const [taxPreset, setTaxPreset] = useState('')
  const disabled = !editing || busy
  const custom = menu.customFields.filter(field => asList(field.data.recordTypes).includes(definition.key))
  const path = base + '/' + definition.key
  const change = (key: string, value: MasterValue) => setValues(prior => ({ ...prior, [key]: value }))
  const vatChoices = menu.fiscalChoices.filter(choice => choice.group === 'VAT' && choice.id !== 'inclusive')
  const discountChoices = menu.fiscalChoices.filter(choice => choice.group === 'Discount')
  const discountReferences = menu.regulatoryReferences.filter(rule => discountChoices.some(choice => choice.id === rule.id))
  const presets = discountReferences.filter(rule => rule.verificationStatus === 'VerifiedScope' && rule.discountCategory)
  const fields = definition.fields.filter(field =>
    field.key !== 'treatment' && (definition.key !== 'items' || values.itemType !== 'Services' || !['inventoryAccount', 'costAccount', 'barcode'].includes(field.key)) &&
    (definition.key !== 'discount-groups' || !['priority', 'combination'].includes(field.key)) &&
    (field.key !== 'tradeName' || values.classification !== 'Individual' || !!values.tradeName) &&
    (field.key !== 'evidence' || values.category !== 'Commercial' || !!values.evidence) &&
    (field.key !== 'maximum' || values.method !== 'Fixed' || !!values.maximum))
  const basics = fields.filter(field => field.required || ['email', 'registeredName', 'description', 'taxGroup', 'components', 'effectiveFrom'].includes(field.key))
  const optional = fields.filter(field => !basics.includes(field) && field.type !== 'custom-values' &&
    (editing || values[field.key] != null))
  function editor(field: MasterField, useRegisteredAddress = false) {
    return <EditorField key={field.key} field={field} id={'master-record-' + field.key}
      value={useRegisteredAddress ? values.registeredAddress : values[field.key]} change={value => change(field.key, value)} base={base}
      menu={allowedRecordTypes && field.type === 'record-types' ? { ...menu, recordTypes: allowedRecordTypes } : menu} kind={definition.key}
      disabled={disabled} readOnly={useRegisteredAddress} error={errors[field.key]?.[0]} />
  }

  function loadTaxPreset() {
    const publishedChoice = vatChoices.find(choice => choice.id === taxPreset)
    const customChoice = publishedChoice?.rate != null ? publishedChoice : undefined
    if (customChoice?.classification && customChoice.treatment) {
      setCode(customChoice.id.toUpperCase())
      setName(customChoice.label)
      setActive(false)
      setValues({ effectiveFrom: manilaDate(), classification: customChoice.classification,
        treatment: 'Exclusive', rounding: 'HalfAway', companyAuthorized: false,
        description: customChoice.note ?? '',
        components: customChoice.classification === 'VATable' ? [{ kind: 'VAT', basis: 'NetSales', rate: String(customChoice.rate) }] : [] })
      return
    }
    const nonVat = taxPreset === 'non-vat'
    setCode(nonVat ? 'PH-NONVAT' : 'PH-VAT12-' + taxPreset.toUpperCase())
    setName(publishedChoice?.label ?? (nonVat ? 'Non-VAT seller' : 'Domestic VAT 12% · ' + taxPreset))
    setActive(false)
    setValues({
      effectiveFrom: manilaDate(), classification: nonVat ? 'NonVAT' : 'VATable',
      treatment: 'Exclusive', rounding: 'HalfAway',
      authority: nonVat ? 'PH-NONVAT-SELLER' : 'PH-NIRC-STANDARD-VAT', description: publishedChoice?.note ?? '',
      components: nonVat ? [] : [{ kind: 'VAT', basis: 'NetSales', rate: '12' }], companyAuthorized: false,
    })
  }

  function loadDiscountPreset() {
    const customChoice = discountChoices.find(choice => choice.id === discountPreset && choice.rate != null)
    if (customChoice?.classification && customChoice.treatment) {
      setCode(customChoice.id.toUpperCase())
      setName(customChoice.label)
      setActive(false)
      setValues({ effectiveFrom: manilaDate(), category: customChoice.classification, method: 'Percentage',
        amount: String(customChoice.rate), scope: customChoice.treatment,
        taxTreatment: 'ReduceBase', companyAuthorized: false, evidence: customChoice.note ?? '' })
      return
    }
    const rule = presets.find(item => item.id === discountPreset)
    if (!rule?.discountCategory || rule.discountRate == null) return
    const publishedChoice = discountChoices.find(choice => choice.id === rule.id)
    setCode(publishedChoice?.code ?? rule.id)
    setName(publishedChoice?.label ?? rule.label)
    setActive(false)
    setValues({
      effectiveFrom: manilaDate(), category: rule.discountCategory, method: 'Percentage', amount: String(rule.discountRate),
      scope: 'Line', taxTreatment: ['AthleteCoach', 'MedalOfValor'].includes(rule.discountCategory) ? 'ReduceBase' : 'VATExempt',
      authority: rule.id, companyAuthorized: false, evidence: publishedChoice?.note ?? '',
    })
  }

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    event.stopPropagation()
    setBusy(true); setError(''); setErrors({})
    try {
      const data = { ...values }
      if (definition.key === 'customers') {
        delete data.discountGroup
        for (const key of ['billingAddress', 'shippingAddress']) {
          if (sameAddress[key]) data[key] = asText(values.registeredAddress)
        }
      }
      if (definition.key === 'discount-groups') {
        delete data.priority
        delete data.combination
      }
      if (definition.key === 'items' && data.itemType === 'Services') {
        delete data.inventoryAccount
        delete data.costAccount
        delete data.barcode
      }
      if (definition.fields.some(field => field.type === 'custom-values')) {
        const permitted = new Set(custom.map(row => row.code))
        data.custom = Object.fromEntries(Object.entries(asObject(values.custom)).filter(([field]) => permitted.has(field)))
      }
      const result = await api<MasterRow>(path + (initial ? '/' + initial.id : ''), initial ? 'PUT' : 'POST',
        { code, name, active, revision: initial?.revision, data })
      await saved(result, initial ? 'Changes saved.' : 'Record created.')
    } catch (failure) {
      if (failure instanceof ApiError) setErrors(failure.fields)
      setError(errorMessage(failure))
    } finally { setBusy(false) }
  }

  async function removeRecord() {
    if (!initial || !initial.active || busy || !window.confirm(`Remove ${initial.name} from active records? Its history will be retained.`)) return
    setBusy(true); setError(''); setErrors({})
    try {
      const result = await api<MasterRow>(path + '/' + initial.id + '/deactivate', 'POST', { revision: initial.revision })
      await saved(result, 'Record removed from active use.')
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }

  return <section className="master-record">
    <div className="master-toolbar">
      <div>{initial && <p>Revision {initial.revision}{initial.verificationStatus ? ' · ' + optionLabel(initial.verificationStatus) : ''}</p>}</div>
      <div className="master-actions">
        {!editing && definition.canWrite && <Button type="button" disabled={busy} onClick={startEdit}>Edit record</Button>}
        {!editing && definition.canWrite && initial?.active && <Button type="button" variant="light" disabled={busy} onClick={() => void removeRecord()}>Delete record</Button>}
        <Button type="button" variant="light" disabled={busy} onClick={close}>{editing ? 'Cancel' : 'Close record'}</Button>
      </div>
    </div>
    <form onSubmit={event => void submit(event)}>
      <fieldset className={editing ? 'master-form-grid' : 'master-form-grid master-readonly'} disabled={disabled}>
        <div className="master-wide master-record-section"><h3>Record identity</h3>
          <label className="master-check"><input type="checkbox" checked={active} onChange={e => setActive(e.target.checked)} /> Active record</label>
        </div>
        <Field id="master-record-code" label="Code" error={errors.code?.[0]}>
          <Input id="master-record-code" value={code} onChange={e => setCode(e.target.value)} required readOnly={!!initial} maxLength={40} />
        </Field>
        <Field id="master-record-name" label="Name" error={errors.name?.[0]}>
          <Input id="master-record-name" value={name} onChange={e => setName(e.target.value)} required maxLength={160} />
        </Field>
        {definition.key === 'tax-groups' && !initial && vatChoices.length > 0 && <div className="master-wide master-record-section">
          <h3>Philippine VAT presets</h3>
          <p>Choose the pricing treatment for your company. Review and authorize the rule before activating it.</p>
          <Field id="master-tax-preset" label="VAT preset">
            <Select id="master-tax-preset" value={taxPreset} onChange={event => setTaxPreset(event.target.value)}>
              <option value="">Select a preset</option>
              {vatChoices.map(choice => <option key={choice.id} value={choice.id}>{choice.label}{choice.rate != null ? ' · ' + choice.rate + '%' : ''}</option>)}
            </Select>
          </Field>
          <Button type="button" variant="light" disabled={!taxPreset} onClick={loadTaxPreset}>Load VAT preset</Button>
        </div>}
        {definition.key === 'discount-groups' && !initial && discountChoices.length > 0 && <div className="master-wide master-record-section">
          <h3>Philippine discount presets</h3>
          <p>Load a preset into your new company record. For statutory discounts, choose eligible items and verify eligibility before use.</p>
          {(presets.length > 0 || discountChoices.some(choice => choice.rate != null)) && <><Field id="master-discount-preset" label="Discount preset">
            <Select id="master-discount-preset" value={discountPreset} onChange={event => setDiscountPreset(event.target.value)}>
              <option value="">Select a preset</option>
              {presets.map(rule => <option key={rule.id} value={rule.id}>
                {discountChoices.find(choice => choice.id === rule.id)?.label ?? rule.label} · {rule.discountRate}%</option>)}
              {discountChoices.filter(choice => choice.rate != null && !presets.some(rule => rule.id === choice.id)).map(choice =>
                <option key={choice.id} value={choice.id}>{choice.label} · {choice.rate}%</option>)}
            </Select>
          </Field>
          <Button type="button" variant="light" disabled={!discountPreset} onClick={loadDiscountPreset}>Load preset</Button></>}
          {discountReferences.some(rule => rule.verificationStatus === 'ReferenceOnly') && <details>
            <summary>Other Philippine discount references</summary>
            <ul>{discountReferences.filter(rule => rule.verificationStatus === 'ReferenceOnly').map(rule =>
              <li key={rule.id}>{discountChoices.find(choice => choice.id === rule.id)?.label ?? rule.label} · Reference only.{' '}
                {discountChoices.find(choice => choice.id === rule.id)?.note ?? rule.restrictions} <a className="text-link"
                href={rule.source} target="_blank" rel="noreferrer">Official source</a></li>)}</ul>
          </details>}
        </div>}
        {definition.fields.length > 0 && <div className="master-wide master-record-section"><h3>{configurationHeading(definition.key)}</h3></div>}
        {basics.map(field => editor(field))}
        {optional.length > 0 && <details className="master-nested master-wide" open={optional.some(field => !!errors[field.key]) || undefined}>
          <summary>Additional details</summary>
          <div className="master-form-grid">{optional.map(field => {
            if (definition.key !== 'customers' || !editing || !addressKeys.includes(field.key)) return editor(field)
            if (field.key !== 'registeredAddress') return null
            return <div className="master-form-grid master-wide" key={field.key}>
              {optional.filter(address => addressKeys.includes(address.key)).map(address => <div className="master-address" key={address.key}>
                {editor(address, sameAddress[address.key] === true)}
                {address.key !== 'registeredAddress' && <label className="master-check">
                  <input type="checkbox" checked={sameAddress[address.key] === true}
                    aria-label={address.label + ' same as registered address'}
                    onChange={event => setSameAddress({ ...sameAddress, [address.key]: event.target.checked })} />
                  Same as registered address
                </label>}
              </div>)}
            </div>
          })}</div>
        </details>}
        {!!custom.length && <fieldset className="master-nested master-wide">
          <legend>Custom fields</legend>
          <div className="master-form-grid">{custom.map(row => {
            const field = customField(row)
            const current = asObject(values.custom)[row.code]
            const fallback = asText(row.data.default)
            const value = current ?? (field.type === 'boolean' && fallback ? fallback.toLowerCase() === 'true' : fallback)
            return <EditorField key={row.code} field={field} id={'master-custom-' + row.code} base={base} menu={menu}
              kind={definition.key} disabled={disabled} value={value} error={errors['custom.' + row.code]?.[0]}
              change={next => change('custom', { ...asObject(values.custom), [row.code]: next })} />
          })}</div>
        </fieldset>}
      </fieldset>
      {error && <ErrorState>{error}</ErrorState>}
      {editing && <Button type="submit" disabled={busy}>{busy ? 'Saving…' : initial ? 'Save changes' : 'Create record'}</Button>}
    </form>
    {history.length > 0 && <details className="master-history">
      <summary>Audit and revision history</summary>
      <div className="master-table" role="region" aria-label="Master-data revision history" tabIndex={0}>
        <Table><thead><tr>{['Revision', 'Change', 'Date and time', 'Effective dates', 'Actor'].map(title => <th scope="col" key={title}>{title}</th>)}</tr></thead>
          <tbody>{history.map(row => <tr key={row.revision}><td>{row.revision}</td><td>{row.action}{row.active ? '' : ' · Inactive'}</td>
            <td>{manilaTimestamp.format(new Date(row.at))}</td><td>{[row.effectiveFrom, row.effectiveThrough].filter(Boolean).join(' to ') || '—'}</td><td>{row.actorId}</td></tr>)}</tbody>
        </Table>
      </div>
      <div className="master-stack">{history.slice(0, 12).map(row => <details key={row.revision}><summary>Revision {row.revision} values</summary>
        <dl className="workspace-definitions">{definition.fields.filter(field => row.data[field.key] != null).map(field => <div key={field.key}>
          <dt>{field.label}</dt><dd>{display(row.data[field.key])}</dd></div>)}</dl>
      </details>)}</div>
    </details>}
  </section>
}

function configurationHeading(kind: string) {
  switch (kind) {
    case 'customers': return 'Customer, tax and payment details'
    case 'items': return 'Units, pricing and tax defaults'
    case 'tax-groups': return 'Tax treatment and effective rules'
    case 'discount-groups': return 'Discount amount, sequence and eligibility'
    default: return 'Configuration'
  }
}

export function singular(label: string) {
  if (label === 'Chart of Accounts') return 'Account'
  if (label === 'Units of Measure') return 'Unit of Measure'
  return label === 'Items and Services' ? 'Item or Service' : label.endsWith('ies') ? label.slice(0, -3) + 'y' : label.replace(/s$/, '')
}
function display(value: MasterValue | undefined) {
  if (typeof value === 'boolean') return value ? 'Yes' : 'No'
  if (value && typeof value === 'object') return JSON.stringify(value)
  return asText(value)
}
function customField(row: MasterRow): MasterField {
  const type = asText(row.data.valueType)
  return { key: row.code, label: row.name, type: type === 'Dropdown' ? 'choice' : type.toLowerCase(),
    required: row.data.required === true, choices: asList(row.data.values).map(asText), reference: asText(row.data.referenceType) || null,
    maxLength: Number(asText(row.data.maximumLength) || 240) }
}

