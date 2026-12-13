import { useEffect, useId, useState } from 'react'
import { Palette } from 'lucide-react'
import { Button, Dialog, DialogContent, Field, Select } from './ui'

const palettes = { 'blue-gray': 'Blue gray', 'classic-blue': 'Classic blue', teal: 'Teal', violet: 'Violet', slate: 'Slate' }
const fonts = { inter: 'Inter', system: 'System', arial: 'Arial' }
const sizes = { compact: 'Compact (90%)', standard: 'Standard (100%)', large: 'Large (110%)', 'extra-large': 'Extra large (125%)' }
type Appearance = { palette: keyof typeof palettes; font: keyof typeof fonts; size: keyof typeof sizes }
const defaults: Appearance = { palette: 'blue-gray', font: 'inter', size: 'standard' }

function load(key: string): Appearance {
  try {
    const value = JSON.parse(localStorage.getItem(key) ?? 'null') as Partial<Appearance> | null
    return {
      palette: value?.palette && Object.hasOwn(palettes, value.palette) ? value.palette : defaults.palette,
      font: value?.font && Object.hasOwn(fonts, value.font) ? value.font : defaults.font,
      size: value?.size && Object.hasOwn(sizes, value.size) ? value.size : defaults.size,
    }
  } catch { return defaults }
}

export function WorkspaceAppearance({ userId }: { userId: string }) {
  const key = 'efiscal-appearance:' + userId
  const id = useId()
  const [value, setValue] = useState(() => load(key))
  const [open, setOpen] = useState(false)
  useEffect(() => {
    const root = document.documentElement
    root.dataset.workspacePalette = value.palette
    root.dataset.workspaceFont = value.font
    root.dataset.workspaceSize = value.size
    return () => {
      delete root.dataset.workspacePalette
      delete root.dataset.workspaceFont
      delete root.dataset.workspaceSize
    }
  }, [value])

  function update(next: Appearance) {
    setValue(next)
    try { localStorage.setItem(key, JSON.stringify(next)) } catch { /* Preferences still apply for the open session. */ }
  }

  return <>
    <Button className="workspace-appearance-button" type="button" variant="light" aria-label="Appearance" onClick={() => setOpen(true)}>
      <Palette size={16} aria-hidden="true" /> <span className="workspace-appearance-label">Appearance</span>
    </Button>
    <Dialog open={open} onOpenChange={setOpen}>
      <DialogContent title="Workspace appearance" description="Your choices are saved in this browser for your account.">
        <div className="workspace-appearance-settings">
        <Field id={id + '-palette'} label="Color palette"><Select id={id + '-palette'} value={value.palette}
          onChange={event => update({ ...value, palette: event.target.value as Appearance['palette'] })}>
          {Object.entries(palettes).map(([option, label]) => <option key={option} value={option}>{label}</option>)}
        </Select></Field>
        <Field id={id + '-font'} label="Font"><Select id={id + '-font'} value={value.font}
          onChange={event => update({ ...value, font: event.target.value as Appearance['font'] })}>
          {Object.entries(fonts).map(([option, label]) => <option key={option} value={option}>{label}</option>)}
        </Select></Field>
        <Field id={id + '-size'} label="Font size"><Select id={id + '-size'} value={value.size}
          onChange={event => update({ ...value, size: event.target.value as Appearance['size'] })}>
          {Object.entries(sizes).map(([option, label]) => <option key={option} value={option}>{label}</option>)}
        </Select></Field>
          <div><Button type="button" variant="light" onClick={() => update(defaults)}>Restore defaults</Button></div>
        </div>
      </DialogContent>
    </Dialog>
  </>
}
