import { Field, Input } from './ui'

export type InvoicePermit = {
  revision: number; permitNumber: string; issuedOn: string; validFrom: string; validThrough: string
  prefix: string; digits: number; firstSerial: number; lastSerial: number; authorityToPrint?: string | null
  authorityToPrintIssuedOn?: string | null; accreditationNumber?: string | null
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
  ['authorityToPrint', 'Authority to Print / OCN', 'text', false],
  ['authorityToPrintIssuedOn', 'ATP issue date', 'date', false],
  ['accreditationNumber', 'Accreditation number', 'text', false],
] as const

export type PermitSeries = Pick<InvoicePermit, 'prefix' | 'digits' | 'firstSerial'>
const defaults: Partial<InvoicePermit> = { prefix: 'SI-', digits: 6, firstSerial: 1 }

export function InvoicePermitFields({ permit, disabled, series }: {
  permit?: Partial<InvoicePermit> | null; disabled?: boolean; series?: PermitSeries
}) {
  return <fieldset className="form-grid" disabled={disabled}>
    {fields.filter(([name]) => !series || !(name in series)).map(([name, label, type, required]) =>
      <Field key={name} id={'invoice-permit-' + name} label={label}>
        <Input id={'invoice-permit-' + name} name={name} type={type} required={required}
          maxLength={name === 'prefix' ? 24 : 80} defaultValue={permit?.[name] ?? defaults[name] ?? undefined}
          min={name === 'digits' ? 6 : type === 'number' ? 1 : undefined}
          max={name === 'digits' ? 12 : name === 'lastSerial' && series ? 10 ** series.digits - 1 : type === 'number' ? 999999999999 : undefined} />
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
    accreditationNumber: value('accreditationNumber') || null,
  }
}
