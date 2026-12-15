import { useEffect, useRef, type PointerEvent } from 'react'
import { Button, Field, Input, Select } from '@/components/ui'
import { SearchDropdown } from '@/components/search-dropdown'
import type { CwtChoice } from '@/lib/document-api'

export const emptyCwt = { choice: '', buyerConfirmed: false, atc: '', classification: '', rate: '', taxBase: '', reference: '' }
type Point = { x: number; y: number }
export type StatutoryIdentity = { category: string; idNumber: string; signature: Point[][] }
export const emptyStatutoryIdentity: StatutoryIdentity = { category: '', idNumber: '', signature: [] }

export function InvoiceFiscalFields({ choices, cwt, changeCwt, identity, changeIdentity, hideIdentity, automaticTaxBase }: {
  choices: CwtChoice[]; cwt: typeof emptyCwt; changeCwt: (value: typeof emptyCwt) => void
  identity: StatutoryIdentity; changeIdentity: (value: StatutoryIdentity) => void; hideIdentity?: boolean; automaticTaxBase: boolean
}) {
  const selected = choices.find(choice => choice.id === cwt.choice)
  const cwtInputs = [
    ['atc', 'Alphanumeric Tax Code (ATC)', 12],
    ['classification', 'Income-payment classification', 120],
    ['rate', 'CWT rate (%)', 12],
    ['taxBase', 'CWT tax base (PHP)', 28],
    ['reference', 'Buyer withholding reference', 120],
  ] as const
  return <>
    <details><summary>Expanded withholding tax (EWT)</summary>
      <div className="doc-stack">
        <Field id="invoice-cwt" label="Expanded withholding tax">
          <SearchDropdown id="invoice-cwt" label="Expanded withholding tax" value={cwt.choice}
            options={choices.map(choice => ({ value: choice.id, label: choice.label + (choice.company ? ' · ' + choice.rate + '%' : '') }))}
            emptyLabel="None" onSearch={() => {}} choose={value => {
              const choice = choices.find(item => item.id === value)
              changeCwt({ ...emptyCwt, choice: choice?.id ?? '', rate: choice?.rate?.toString() ?? '',
                atc: choice?.atc ?? '', classification: choice?.classification ?? '' })
            }} />
        </Field>
        {selected && <>
          <div className="doc-grid">{cwtInputs.map(([key, title, max]) => <Field key={key} id={'invoice-cwt-' + key} label={title}>
            <Input id={'invoice-cwt-' + key} value={cwt[key]} maxLength={max}
              inputMode={key === 'rate' || key === 'taxBase' ? 'decimal' : undefined}
              readOnly={(key === 'taxBase' && automaticTaxBase) || (key === 'rate' && selected.rate !== null) ||
                (key === 'atc' && !!selected.atc) || (key === 'classification' && !!selected.classification)}
              onChange={event => changeCwt({ ...cwt, [key]: event.target.value })} />
          </Field>)}</div>
          <label className="doc-check"><input type="checkbox" checked={cwt.buyerConfirmed}
            onChange={event => changeCwt({ ...cwt, buyerConfirmed: event.target.checked })} />
            The buyer confirmed their withholding-agent status and the CWT details.
          </label>
        </>}
      </div>
    </details>
    {!hideIdentity && <details open={identity.category ? true : undefined}><summary>Statutory discount ID and signature</summary>
      <div className="doc-stack">
        <Field id="invoice-discount-id-type" label="Statutory discount category"><Select id="invoice-discount-id-type" value={identity.category}
          onChange={event => changeIdentity({ ...emptyStatutoryIdentity, category: event.target.value })}>
          <option value="">No statutory discount</option>
          <option value="SeniorCitizen">Senior Citizen</option>
          <option value="PWD">Person with Disability (PWD)</option>
          <option value="AthleteCoach">National Athlete or Coach (NAAC)</option>
          <option value="MedalOfValor">Medal of Valor (MOV)</option>
          <option value="SoloParent">Solo Parent</option>
        </Select></Field>
        {identity.category && <>
          <Field id="invoice-discount-id" label="Statutory or government-issued ID number">
            <Input id="invoice-discount-id" value={identity.idNumber} autoComplete="off" maxLength={80}
              onChange={event => changeIdentity({ ...identity, idNumber: event.target.value })} />
          </Field>
          <SignaturePad value={identity.signature} change={signature => changeIdentity({ ...identity, signature })} />
        </>}
      </div>
    </details>}
  </>
}

export function SignaturePad({ value, change }: { value: Point[][]; change: (value: Point[][]) => void }) {
  const canvas = useRef<HTMLCanvasElement>(null)
  const stroke = useRef<Point[]>([])
  const pointer = useRef<number | null>(null)
  const pointCount = value.reduce((total, line) => total + line.length, 0)

  useEffect(() => {
    const ctx = canvas.current?.getContext('2d')
    if (!ctx) return
    ctx.clearRect(0, 0, 1000, 300)
    ctx.strokeStyle = '#182b46'
    ctx.lineWidth = 5
    ctx.lineCap = 'round'
    for (const line of value) {
      ctx.beginPath()
      ctx.moveTo(line[0].x, line[0].y)
      line.slice(1).forEach(point => ctx.lineTo(point.x, point.y))
      ctx.stroke()
    }
  }, [value])

  function location(event: PointerEvent<HTMLCanvasElement>) {
    const box = event.currentTarget.getBoundingClientRect()
    return {
      x: Math.round(Math.max(0, Math.min(1000, (event.clientX - box.left) * 1000 / box.width))),
      y: Math.round(Math.max(0, Math.min(300, (event.clientY - box.top) * 300 / box.height))),
    }
  }

  function finish(event: PointerEvent<HTMLCanvasElement>, canceled: boolean) {
    if (pointer.current !== event.pointerId) return
    pointer.current = null
    const line = stroke.current
    stroke.current = []
    change(!canceled && line.length > 1 ? [...value, line] : [...value])
  }

  return <div className="doc-stack">
    <span id="invoice-signature-label">Buyer signature</span>
    <canvas ref={canvas} className="doc-signature-pad" width={1000} height={300} aria-labelledby="invoice-signature-label"
      onPointerDown={event => {
        if (event.button !== 0 || pointer.current !== null || value.length >= 24 || pointCount >= 1199) return
        event.currentTarget.setPointerCapture(event.pointerId)
        pointer.current = event.pointerId
        stroke.current = [location(event)]
      }}
      onPointerMove={event => {
        if (pointer.current !== event.pointerId || pointCount + stroke.current.length >= 1200) return
        const last = stroke.current.at(-1)!
        const next = location(event)
        if (last.x === next.x && last.y === next.y) return
        stroke.current.push(next)
        const context = event.currentTarget.getContext('2d')
        if (!context) return
        context.beginPath()
        context.moveTo(last.x, last.y)
        context.lineTo(next.x, next.y)
        context.stroke()
      }}
      onPointerUp={event => finish(event, false)} onPointerCancel={event => finish(event, true)} />
    <div className="doc-actions">
      <Button type="button" variant="light" disabled={!value.length} onClick={() => change([])}>Clear signature</Button>
      <span role="status">{value.length ? 'Signature captured' : 'Sign in the box using a mouse, stylus, or touch.'}</span>
    </div>
  </div>
}
