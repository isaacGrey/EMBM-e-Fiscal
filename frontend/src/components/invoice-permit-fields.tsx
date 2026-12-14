import { useState } from 'react'
import { Field, Input } from './ui'

export type InvoicePermit = {
  revision: number; permitNumber: string; issuedOn: string; validFrom: string; validThrough: string
  prefix: string; digits: number; firstSerial: number; lastSerial: number; authorityToPrint?: string | null
  authorityToPrintIssuedOn?: string | null; ocn?: string | null; accreditationNumber?: string | null
}

const fields = [
  ['permitNumber', 'Permit to Issue (PTI) number', 'text', true],
  ['issuedOn', 'PTI issue date', 'date', true],
  ['validFrom', 'Valid from', 'date', true],
  ['validThrough', 'Valid through', 'date', true],
  ['prefix', 'Approved serial prefix', 'text', true],
  ['digits', 'Serial digits', 'number', true],
  ['firstSerial', 'First approved serial', 'number', true],
  ['lastSerial', 'Last approved serial', 'number', true],
  ['authorityToPrint', 'Authority to Print (ATP)', 'text', false],
  ['authorityToPrintIssuedOn', 'ATP issue date', 'date', false],
  ['ocn', 'OCN', 'text', false],
  ['accreditationNumber', 'Accreditation number', 'text', false],
] as const

export type PermitSeries = Pick<InvoicePermit, 'prefix' | 'digits' | 'firstSerial'>
const defaults: Partial<InvoicePermit> = { prefix: 'SI-', digits: 6, firstSerial: 1 }

export function SerialInput({ id, name, digits, initial, change }: {
  id: string; name?: string; digits: number; initial?: number; change?: (value: number) => void
}) {
  const [value, setValue] = useState(initial === undefined ? '' : String(initial))
  const [focused, setFocused] = useState(false)
  const width = Number.isInteger(digits) && digits >= 3 && digits <= 12 ? digits : 12
  const serial = value.replace(/^0+(?=[0-9])/, '')
  return <Input id={id} name={name} type="text" inputMode="numeric" required
    pattern={`(?=.*[1-9])[0-9]{1,${width}}`} title={`Enter a positive serial of up to ${width} digits.`}
    value={focused || value === '' ? value : serial.padStart(width, '0')}
    onFocus={event => { setValue(event.target.value); setFocused(true) }}
    onBlur={() => { setValue(serial); setFocused(false) }}
    onChange={event => {
      const next = event.target.value
      if (!/^[0-9]{0,12}$/.test(next)) return
      setValue(next)
      change?.(Number(next))
    }} />
}

export function InvoicePermitFields({ permit, disabled, series }: {
  permit?: Partial<InvoicePermit> | null; disabled?: boolean; series?: PermitSeries
}) {
  const [digits, setDigits] = useState(String(permit?.digits ?? defaults.digits))
  return <fieldset className="form-grid" disabled={disabled}>
    {fields.filter(([name]) => !series || !(name in series)).map(([name, label, type, required]) =>
      <Field key={name} id={'invoice-permit-' + name} label={label}>
        {name === 'firstSerial' || name === 'lastSerial' ?
          <SerialInput id={'invoice-permit-' + name} name={name} digits={series?.digits ?? Number(digits)}
            initial={permit?.[name] ?? defaults[name]} /> :
          name === 'digits' ? <Input id="invoice-permit-digits" name={name} type="number" min={6} max={12}
            value={digits} onChange={event => setDigits(event.target.value)} required /> :
          <Input id={'invoice-permit-' + name} name={name} type={type} required={required}
            maxLength={name === 'prefix' ? 24 : 80} defaultValue={permit?.[name] ?? defaults[name] ?? undefined} />}
      </Field>)}
  </fieldset>
}

export function permitValues(form: FormData, series?: PermitSeries): Omit<InvoicePermit, 'revision'> {
  const value = (name: string) => String(form.get(name) ?? '').trim()
  return {
    permitNumber: value('permitNumber'), issuedOn: value('issuedOn'), validFrom: value('validFrom'), validThrough: value('validThrough'),
    prefix: series?.prefix ?? value('prefix'), digits: series?.digits ?? Number(value('digits')),
    firstSerial: series?.firstSerial ?? Number(value('firstSerial')), lastSerial: Number(value('lastSerial')),
    authorityToPrint: value('authorityToPrint') || null, authorityToPrintIssuedOn: value('authorityToPrintIssuedOn') || null,
    ocn: value('ocn') || null, accreditationNumber: value('accreditationNumber') || null,
  }
}
