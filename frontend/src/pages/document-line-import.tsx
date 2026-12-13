import { useRef, useState } from 'react'
import { Button, ErrorState, Field, Input, Table } from '@/components/ui'
import { api, errorMessage } from '@/lib/account-api'
import { decimalEntry } from '@/lib/document-api'
import type { LineDraft } from './document-line-fields'

type ImportRow = { itemId: string; quantity: string; unitPrice: string | null; description: string | null;
  unitId: string | null; taxGroupId: string | null; discountGroupIds: string[] | null; accountId: string | null }
type ImportResult = { lines: ImportRow[]; errors: { row: number; field: string; message: string }[] }

export function DocumentLineImport({ path, available, append }: {
  path: string; available: number; append: (rows: Partial<LineDraft>[]) => void
}) {
  const [file, setFile] = useState<File>()
  const input = useRef<HTMLInputElement>(null)
  const [validated, setValidated] = useState<ImportRow[]>([])
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)
  const [issues, setIssues] = useState<ImportResult['errors']>([])

  async function load() {
    if (!file || busy) return
    const data = new FormData()
    data.append('file', file)
    setError(''); setNotice(''); setIssues([]); setValidated([]); setBusy(true)
    try {
      const result = await api<ImportResult>(path + '/line-import', 'POST', data)
      if (result.errors.length) setIssues(result.errors)
      else setValidated(result.lines)
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }

  function addLines() {
    if (validated.length > available) { setError(`This form has room for ${available} more lines.`); return }
    append(validated.map(row => ({ ...row, quantity: decimalEntry(row.quantity), unitPrice: decimalEntry(row.unitPrice ?? ''), description: row.description ?? '',
      unitId: row.unitId ?? '', taxGroupId: row.taxGroupId ?? '', accountId: row.accountId ?? '' })))
    setNotice(validated.length + (validated.length === 1 ? ' line added. ' : ' lines added. ') + 'Calculate totals to review.')
    setValidated([]); setFile(undefined); setError('')
    if (input.current) input.current.value = ''
  }

  return <details className="doc-option">
    <summary>Import lines from Excel</summary>
    <div className="doc-stack">
      <a className="text-link" href={'/api' + path + '/line-template'} download>Download line items Excel template</a>
      <p className="doc-note">Enter item codes and quantities. Optional columns use codes from this company. Leave discount codes blank to use the default or enter !NONE to skip discounts. Separate multiple codes with semicolons.</p>
      <Field id="doc-line-workbook" label="Line items workbook (.xlsx)">
        <Input ref={input} id="doc-line-workbook" type="file" accept=".xlsx" disabled={busy}
          onChange={event => { setFile(event.target.files?.[0]); setError(''); setNotice(''); setIssues([]); setValidated([]) }} />
      </Field>
      {error && <ErrorState>{error}</ErrorState>}
      {notice && <p role="status">{notice}</p>}
      {issues.length > 0 && <div className="doc-table" role="region" aria-label="Line import errors" tabIndex={0}>
        <Table><thead><tr><th>Row</th><th>Field</th><th>Issue</th></tr></thead><tbody>
          {issues.map(issue => <tr key={issue.row}><td>{issue.row}</td><td>{issue.field}</td><td>{issue.message}</td></tr>)}
        </tbody></Table>
      </div>}
      <div className="doc-actions"><Button type="button" variant="light" disabled={!file || busy || !available} onClick={() => void load()}>
        {busy ? 'Validating workbook…' : 'Validate workbook'}
      </Button>
        {validated.length > 0 && <Button type="button" variant="light" onClick={addLines}>Add {validated.length} {validated.length === 1 ? 'line' : 'lines'} to form</Button>}
      </div>
    </div>
  </details>
}
