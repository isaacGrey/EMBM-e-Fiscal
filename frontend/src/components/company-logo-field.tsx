import { useRef, useState } from 'react'
import { errorMessage } from '@/lib/account-api'
import { invoiceLogoSize, logoUploadLimit, readCompanyLogo } from '@/lib/company-logo'
import { Button, Field, Input } from './ui'

export type CompanyLogo = { dataUrl: string; width?: number; height?: number }

export function CompanyLogoField({ id, label = 'Company logo (PNG)', logo, onChange, onBlocked }: {
  id: string; label?: string; logo: CompanyLogo | null
  onChange: (logo: CompanyLogo | null) => void; onBlocked: (blocked: boolean) => void
}) {
  const input = useRef<HTMLInputElement>(null)
  const [error, setError] = useState('')
  const [loading, setLoading] = useState(false)

  async function load(file?: File) {
    if (!file) return
    setError('')
    setLoading(true)
    onBlocked(true)
    try {
      onChange(await readCompanyLogo(file))
      onBlocked(false)
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setLoading(false) }
  }

  function remove() {
    onChange(null)
    setError('')
    onBlocked(false)
    if (input.current) input.current.value = ''
  }

  return <div>
    <Field id={id} label={label} error={error || undefined}>
      <Input id={id} type="file" accept="image/png" ref={input} disabled={loading}
        aria-describedby={id + '-limits'} aria-invalid={!!error} onChange={event => void load(event.target.files?.[0])} />
    </Field>
    <small id={id + '-limits'}>{logoUploadLimit} {invoiceLogoSize}</small>
    {(logo || error) && <div className="onboarding-logo">
      {logo && <img alt="Company logo preview" src={logo.dataUrl} width={48} height={48} style={{ objectFit: 'contain' }} />}
      {logo?.width && logo.height && <span>{logo.width} × {logo.height} px</span>}
      <Button type="button" variant="light" disabled={loading} onClick={remove}>Remove logo</Button>
    </div>}
  </div>
}
