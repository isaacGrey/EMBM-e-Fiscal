import { useRef, useState } from 'react'
import { Button, Field, Select } from './ui'
import './template-variable-editor.css'

type TextField = { id: string; label: string; value: string; limit: number; rows: number; change: (value: string) => void }
const mime = 'application/x-efiscal-template-field'
export const variableLabel = (field: string) => field
  .replace(/([A-Z])([A-Z][a-z])/g, '$1 $2').replace(/([a-z])([A-Z])/g, '$1 $2')

export function TemplateVariableEditor({ fields, variables }: { fields: TextField[]; variables: string[] }) {
  const [target, setTarget] = useState(fields[0].id)
  const inputs = useRef(new Map<string, HTMLTextAreaElement>())

  function insert(id: string, variable: string) {
    const field = fields.find(item => item.id === id)
    if (!field || !variables.includes(variable)) return
    const input = inputs.current.get(id)
    const start = input?.selectionStart ?? field.value.length
    const end = input?.selectionEnd ?? start
    const token = '{{' + variable + '}}'
    const next = field.value.slice(0, start) + token + field.value.slice(end)
    if (next.length > field.limit) return
    field.change(next)
    requestAnimationFrame(() => {
      input?.focus()
      input?.setSelectionRange(start + token.length, start + token.length)
    })
  }

  return <div className="template-field-editor">
    {fields.map(field => <Field key={field.id} id={field.id} label={field.label}>
      <textarea id={field.id} className="control" rows={field.rows} maxLength={field.limit} value={field.value}
        ref={input => { if (input) inputs.current.set(field.id, input); else inputs.current.delete(field.id) }}
        onFocus={() => setTarget(field.id)} onChange={event => field.change(event.target.value)}
        onDragOver={event => { if (event.dataTransfer.types.includes(mime)) event.preventDefault() }}
        onDrop={event => {
          const name = event.dataTransfer.getData(mime)
          if (!name) return
          event.preventDefault()
          insert(field.id, name)
        }} />
    </Field>)}
    <details className="template-variables">
      <summary>Insert document fields</summary>
      <p>Drag a field into the text area or select it to insert at the cursor.</p>
      {fields.length > 1 && <Field id={fields[0].id + '-target'} label="Insert into">
        <Select id={fields[0].id + '-target'} value={target} onChange={event => setTarget(event.target.value)}>
          {fields.map(field => <option key={field.id} value={field.id}>{field.label}</option>)}
        </Select>
      </Field>}
      <div className="template-variable-list">
        {variables.map(name => <Button key={name} type="button" variant="light" draggable
          title={'{{' + name + '}}'} onDragStart={event => event.dataTransfer.setData(mime, name)}
          onClick={() => insert(target, name)}>{variableLabel(name)}</Button>)}
      </div>
    </details>
  </div>
}
