import { useState, type FormEvent } from 'react'
import { Check, ChevronLeft, ChevronRight } from 'lucide-react'
import { Button, Card, ErrorState, Field, Input, Select } from './ui'
import { api, errorMessage, manilaDate, type BranchInput, type CompanyInput, type RdoReference, type TaxpayerInput } from '@/lib/account-api'
import { CompanyLogoField, type CompanyLogo } from './company-logo-field'
import { InvoicePermitFields, SerialInput, permitValues } from './invoice-permit-fields'

const emptyCompany: CompanyInput = { code: '', registeredName: '', tradeName: '', businessClassification: '', address: '', email: '', phone: '' }
const emptyTaxpayer: TaxpayerInput = { tin: '', vatStatus: '', rdoCode: '', effectiveFrom: '', registrationDetails: '', permitReference: '' }
export const emptyBranch: BranchInput = { type: 'HeadOffice', code: '', name: '', address: '', taxRegistration: '', rdoCode: '', contact: '', requireClass: false }

type Spec<T> = { name: keyof T & string; label: string; maxLength?: number; required?: boolean; type?: string; pattern?: string }
const companyFields: Spec<CompanyInput>[] = [
  { name: 'code', label: 'Company File Code', maxLength: 20, required: true, pattern: '[A-Za-z0-9][A-Za-z0-9\\-]{1,19}' },
  { name: 'registeredName', label: 'Registered Business Name', maxLength: 150, required: true },
  { name: 'tradeName', label: 'Trade Name', maxLength: 150 },
  { name: 'businessClassification', label: 'Business Classification', maxLength: 60, required: true },
  { name: 'address', label: 'Registered Address', maxLength: 300, required: true, type: 'textarea' },
  { name: 'email', label: 'Business Email', maxLength: 254, type: 'email', required: true },
  { name: 'phone', label: 'Contact Number', maxLength: 30, type: 'tel', required: true },
]
const branchFields: Spec<Omit<BranchInput, 'requireClass'>>[] = [
  { name: 'code', label: 'Branch Code', maxLength: 20, required: true, pattern: '[A-Za-z0-9][A-Za-z0-9\\-]{1,19}' },
  { name: 'name', label: 'Registered Branch Name', maxLength: 150, required: true },
  { name: 'address', label: 'Branch Address', maxLength: 300, required: true },
  { name: 'taxRegistration', label: 'Branch Tax Registration', maxLength: 120 },
  { name: 'contact', label: 'Branch Contact Information', maxLength: 80 },
]
const taxFields: Spec<TaxpayerInput>[] = [
  { name: 'tin', label: 'Registered TIN', maxLength: 16, required: true, pattern: '[0-9]{3}-?[0-9]{3}-?[0-9]{3}(-?[0-9]{3})?' },
  { name: 'registrationDetails', label: 'Registration Details', maxLength: 500 },
]

function Fields<T extends Record<string, string>>({ prefix, specs, value, change }: { prefix: string; specs: Spec<T>[]; value: T; change: (value: T) => void }) {
  return <>{specs.map(({ name, label, ...input }) => <Field key={name} id={prefix + '-' + name} label={label}>
    {input.type === 'textarea'
      ? <textarea className="control" id={prefix + '-' + name} rows={3} maxLength={input.maxLength} required={input.required}
        value={value[name] ?? ''} onChange={event => change({ ...value, [name]: event.target.value })} />
      : <Input id={prefix + '-' + name} value={value[name] ?? ''} onChange={event => change({ ...value, [name]: event.target.value })} {...input} />}
  </Field>)}</>
}

export function CompanyFields({ value, change }: { value: CompanyInput; change: (value: CompanyInput) => void }) {
  return <div className="form-grid"><Fields prefix="company" specs={companyFields} value={value} change={change} /></div>
}

function RdoSelect({ id, value, change, options, required }: { id: string; value: string; change: (code: string) => void; options: RdoReference[]; required?: boolean }) {
  return <Field id={id} label={required ? 'Registered RDO' : 'Branch Registered RDO (optional)'}>
    <Select id={id} value={value} onChange={event => change(event.target.value)} required={required}>
      <option value="">{required ? 'Choose a registered RDO' : 'No separate branch assignment'}</option>
      {options.map(rdo => <option key={rdo.code} value={rdo.code}>{rdo.code} · {rdo.name}</option>)}
    </Select>
  </Field>
}

export function TaxpayerFields({ value, change, rdos }: { value: TaxpayerInput; change: (value: TaxpayerInput) => void; rdos: RdoReference[] }) {
  return <>
    <div className="form-grid">
      <Fields prefix="taxpayer" specs={taxFields} value={value} change={change} />
      <Field id="vat-status" label="VAT Registration Status"><Select id="vat-status" value={value.vatStatus} required onChange={event => change({ ...value, vatStatus: event.target.value })}>
        <option value="">Choose a status</option><option value="VAT">VAT registered</option><option value="NonVAT">Non-VAT</option><option value="Exempt">Exempt</option>
      </Select></Field>
      <RdoSelect id="registered-rdo" options={rdos} value={value.rdoCode} change={code => change({ ...value, rdoCode: code })} required />
      <Field id="rdo-effective" label="RDO Effective Date"><Input id="rdo-effective" type="date" value={value.effectiveFrom}
        max={manilaDate()} required onChange={event => change({ ...value, effectiveFrom: event.target.value })} /></Field>
    </div>
    {rdos.some(rdo => rdo.developmentFixture) && <p className="content-note">Fictional development offices are included. They are not official BIR reference data.</p>}
    {rdos.length === 0 && <ErrorState>The registered RDO list is empty. Ask your administrator to import reference data.</ErrorState>}
  </>
}

export function BranchFields({ value, change, rdos, headOfficeOnly = false }: {
  value: BranchInput; change: (value: BranchInput) => void; rdos: RdoReference[]; headOfficeOnly?: boolean
}) {
  const { requireClass, ...details } = value
  return <div className="form-grid">
    {!headOfficeOnly && <Field id="branch-type" label="Location Type"><Select id="branch-type" value={value.type} onChange={event => change({ ...value, type: event.target.value })}>
      <option value="HeadOffice">Head Office</option><option value="Branch">Branch</option>
    </Select></Field>}
    <Fields prefix="branch" specs={branchFields} value={details} change={next => change({ ...next, requireClass })} />
    <RdoSelect id="branch-rdo" options={rdos} value={value.rdoCode} change={code => change({ ...value, rdoCode: code })} />
    <label className="connect-check"><input type="checkbox" checked={value.requireClass}
      onChange={event => change({ ...value, requireClass: event.target.checked })} /> Require Class on transactions</label>
  </div>
}

const steps = ['Registered Business Information', 'Taxpayer Registration', 'Branch Configuration', 'Review', 'Complete Company Setup']
const initialSeries = [
  { type: 'SalesInvoice', label: 'Sales Invoice', prefix: 'SI-', digits: 6, initialNumber: 1 },
  { type: 'CreditMemo', label: 'Credit Memo', prefix: 'CM-', digits: 6, initialNumber: 1 },
  { type: 'SalesOrder', label: 'Sales Order', prefix: 'SO-', digits: 6, initialNumber: 1 },
]

export type CreatedCompany = { id: string; code: string; registeredName: string; databaseProvisioned?: boolean }

export function CompanyWizard({ path, rdos, complete, suggestedCompany, suggestedTaxpayer, suggestedLogo }: {
  path: string; rdos: RdoReference[]; complete: (company: CreatedCompany) => void
  suggestedCompany?: Partial<Omit<CompanyInput, 'code'>>
  suggestedTaxpayer?: Partial<Pick<TaxpayerInput, 'tin' | 'vatStatus' | 'rdoCode' | 'registrationDetails'>>
  suggestedLogo?: string | null
}) {
  const [index, setIndex] = useState(0)
  const [operationId] = useState(() => crypto.randomUUID())
  const [company, setCompany] = useState({ ...emptyCompany, ...suggestedCompany })
  const [taxpayer, setTaxpayer] = useState({ ...emptyTaxpayer, effectiveFrom: manilaDate(), ...suggestedTaxpayer })
  const [branch, setBranch] = useState({ ...emptyBranch, address: suggestedCompany?.address ?? '' })
  const [hasBranches, setHasBranches] = useState(false)
  const [logo, setLogo] = useState<CompanyLogo | null>(() => suggestedLogo ? { dataUrl: suggestedLogo } : null)
  const [logoBlocked, setLogoBlocked] = useState(false)
  const [series, setSeries] = useState(initialSeries)
  const [startDate, setStartDate] = useState(manilaDate())
  const [recordPermit, setRecordPermit] = useState(false)
  const [permit, setPermit] = useState<ReturnType<typeof permitValues> | null>(null)
  const invoiceSeries = { prefix: series[0].prefix, digits: series[0].digits, firstSerial: series[0].initialNumber }
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const review = [
    ['Company file', company.code + ' · ' + company.registeredName],
    ['Contact', company.email + ' · ' + company.phone],
    ['Address', company.address],
    ['Taxpayer', taxpayer.tin + ' · ' + taxpayer.vatStatus],
    ['Registered RDO', taxpayer.rdoCode + ' · ' + (rdos.find(rdo => rdo.code === taxpayer.rdoCode)?.name ?? '')],
    ['Effective date', taxpayer.effectiveFrom],
    ['Locations', hasBranches ? 'Company has branches' : 'Head office only'],
    [branch.type === 'HeadOffice' ? 'Head office' : 'Branch', branch.code + ' · ' + branch.name],
    ['Location address', branch.address],
    ['Company logo', logo?.width && logo.height ? `${logo.width} × ${logo.height} px` : logo ? 'Logo selected' : 'No logo selected'],
  ]

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (logoBlocked) return
    if (index < steps.length - 1) {
      setError('')
      if (index === 3 && recordPermit) {
        const approved = permitValues(new FormData(event.currentTarget), invoiceSeries)
        if (startDate < approved.validFrom || startDate > approved.validThrough || approved.lastSerial < approved.firstSerial) {
          setError('The numbering date and first invoice number must fall within the approved PTI dates and serial range.')
          return
        }
        setPermit(approved)
      }
      setIndex(index + 1)
      return
    }
    setBusy(true)
    setError('')
    try {
      const numbering = series.map(({ type, prefix, digits, initialNumber }) => ({ type, prefix, digits, initialNumber, effectiveFrom: startDate }))
      const created = await api<CreatedCompany>(path + '/companies', 'POST', {
        company, taxpayer, branch, hasBranches, logo: logo?.dataUrl ?? null, numbering, operationId,
        invoicePermit: recordPermit && permit ? { ...permit, expectedRevision: 0 } : null,
      })
      complete(created)
    } catch (failure) {
      setError(errorMessage(failure))
      setBusy(false)
    }
  }
  return <Card className="workspace-card wizard">
    <ol className="wizard-progress" aria-label="Company setup progress">{steps.map((step, position) =>
      <li key={step} aria-current={position === index ? 'step' : undefined}><span>{position < index ? <Check size={13} /> : position + 1}</span>{step}</li>)}</ol>
    <h2>{steps[index]}</h2>
    <form className="workspace-form" onSubmit={event => void submit(event)}>
      {index === 0 && <><CompanyFields value={company} change={setCompany} />
        <CompanyLogoField id="setup-company-logo" logo={logo} onChange={setLogo} onBlocked={setLogoBlocked} />
      </>}
      {index === 1 && <TaxpayerFields value={taxpayer} change={setTaxpayer} rdos={rdos} />}
      {index === 2 && <>
        <label className="connect-check"><input type="checkbox" checked={hasBranches}
          onChange={event => {
            setHasBranches(event.target.checked)
            if (!event.target.checked) setBranch(current => ({ ...current, type: 'HeadOffice' }))
          }} /> This company has branches</label>
        <p className="content-note">{hasBranches ? 'Additional locations can be added from the vendor company record.' :
          'Enter the head office details for this company’s transactions.'}</p>
        <BranchFields value={branch} change={setBranch} rdos={rdos} headOfficeOnly={!hasBranches} />
      </>}
      {index === 3 && <><dl className="workspace-definitions">{review.map(([label, value]) => <div key={label}><dt>{label}</dt><dd>{value}</dd></div>)}</dl>
        <h3>Document numbering</h3>
        <p>Set the initial series for each document type. Only EMBM vendor users can publish later revisions.</p>
          <Field id="series-start" label="Numbering effective date"><Input id="series-start" value={startDate} type="date" required
            onChange={event => setStartDate(event.target.value)} /></Field>
          {series.map((row, i) => <fieldset key={row.type} className="form-grid onboarding-numbering"><legend>{row.label}</legend>
            {(['prefix', 'digits', 'initialNumber'] as const).map(field => {
              const id = 'setup-series-' + row.type + '-' + field
              const label = { prefix: 'Prefix', digits: 'Digits', initialNumber: 'Next number' }[field]
              return <Field id={id} key={field} label={row.label + ' ' + label.toLowerCase()}>
                {field === 'initialNumber' ? <SerialInput id={id} initial={row.initialNumber} digits={row.digits}
                  change={value => setSeries(previous => previous.map((item, index) =>
                    index === i ? { ...item, initialNumber: value } : item))} /> :
                <Input id={id} value={row[field]} required type={field === 'prefix' ? 'text' : 'number'}
                  min={field === 'digits' ? 6 : undefined}
                  max={field === 'digits' ? 12 : undefined}
                  maxLength={field === 'prefix' ? 24 : undefined}
                  onChange={event => setSeries(previous => previous.map((item, index) =>
                    index === i ? { ...item, [field]: field === 'prefix' ? event.target.value : Number(event.target.value) } : item))} />}
              </Field>
            })}
          </fieldset>)}
        <h3>Approved Sales Invoice PTI</h3>
        <label className="master-check"><input type="checkbox" checked={recordPermit}
          onChange={event => setRecordPermit(event.target.checked)} /> Enter approved PTI during setup</label>
        {recordPermit ? <>
          <p>The approved prefix, digit count and first serial come from the Sales Invoice series above.</p>
          <InvoicePermitFields permit={permit} series={invoiceSeries} />
        </> : <p>You can enter the approved PTI later from the vendor company register.</p>}
      </>}
      {index === 4 && <>
        <p>Company setup saves the company profile, initial location, and the three numbering series. The next step is to grant company access.</p>
        {recordPermit && permit && <p>Approved PTI {permit.permitNumber} · Valid {permit.validFrom} to {permit.validThrough}</p>}
      </>}
      {error && <ErrorState>{error}</ErrorState>}
      <div className="access-actions">
        {index > 0 && <Button type="button" variant="light" disabled={busy} onClick={() => { setError(''); setIndex(index - 1) }}><ChevronLeft size={16} /> Back</Button>}
        <Button type="submit" disabled={busy || logoBlocked || (index === 1 && !rdos.length)}>
          {index === 4 ? busy ? 'Completing setup…' : 'Complete Company Setup' : 'Continue'} <ChevronRight size={16} />
        </Button>
      </div>
    </form>
  </Card>
}
