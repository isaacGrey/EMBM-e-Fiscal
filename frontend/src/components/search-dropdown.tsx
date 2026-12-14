import { useEffect, useRef, useState, type KeyboardEvent } from 'react'
import { ChevronDown } from 'lucide-react'
import { Button, Input } from './ui'
import './search-dropdown.css'

type Option = { value: string; label: string }

export function SearchDropdown({ id, label, options, value, emptyLabel = "Select an option", disabled, required, loading, onSearch, choose }: {
  id: string; label: string; options: Option[]; value: string; emptyLabel?: string; disabled?: boolean; required?: boolean; loading?: boolean; onSearch: (search: string) => void; choose: (value: string) => void
}) {
  const [open, setOpen] = useState(false)
  const [search, setSearch] = useState('')
  const [highlight, setHighlight] = useState(0)
  const root = useRef<HTMLDivElement>(null)
  const trigger = useRef<HTMLButtonElement>(null)
  const list = id + '-search-results'

  useEffect(() => {
    if (!open) return
    const dismiss = (event: PointerEvent) => {
      if (event.target instanceof Node && !root.current?.contains(event.target)) setOpen(false)
    }
    document.addEventListener('pointerdown', dismiss)
    return () => document.removeEventListener('pointerdown', dismiss)
  }, [open])

  function close() {
    setOpen(false)
    trigger.current?.focus()
  }
  const matches = [...(required ? [] : [{ value: '', label: emptyLabel }]), ...options.filter(option =>
    !search || option.label.toLowerCase().includes(search.trim().toLowerCase()))]
  function select(value: string) { choose(value); close() }
  function toggle() {
    if (open) { close(); return }
    setSearch(''); onSearch(''); setHighlight(0); setOpen(true)
  }
  function onKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    if (event.key === 'Tab') { setOpen(false); return }
    const keys = ['ArrowDown', 'ArrowUp', 'Escape', 'Enter']
    if (!keys.includes(event.key)) return
    event.preventDefault()
    if (event.key === 'Escape') close()
    if (event.key === 'ArrowDown') setHighlight(index => Math.min(index + 1, Math.max(matches.length - 1, 0)))
    if (event.key === 'ArrowUp') setHighlight(index => Math.max(index - 1, 0))
    if (event.key === 'Enter' && !loading && matches[highlight]) select(matches[highlight].value)
  }

  return <div className="record-search" ref={root}>
    <Button id={id} ref={trigger} type="button" className="record-search-trigger" variant="light" aria-label={label}
      data-selected-value={value} disabled={disabled} aria-haspopup="listbox" aria-expanded={open} aria-controls={open ? list : undefined}
      onClick={toggle} onKeyDown={event => {
        if (!open && (event.key === 'ArrowDown' || event.key === 'ArrowUp')) { event.preventDefault(); toggle() }
      }}>
      <span>{options.find(option => option.value === value)?.label ?? emptyLabel}</span><ChevronDown size={16} aria-hidden="true" />
    </Button>
    {open && <div className="record-search-menu">
      <Input type="search" autoFocus role="combobox" aria-label={'Find ' + label.toLowerCase()} aria-expanded="true"
        aria-autocomplete="list" aria-controls={list} aria-activedescendant={!loading && matches[highlight] ? list + '-' + highlight : undefined}
        value={search} maxLength={120} placeholder="Search by code or name" onKeyDown={onKeyDown} onChange={event => {
          setSearch(event.target.value); setHighlight(0); onSearch(event.target.value)
        }} />
      <ul id={list} role="listbox" aria-label={label + ' results'} aria-busy={loading}>
        {!loading && matches.map(({ value, label }, index) => <li key={value} id={list + '-' + index} role="option" data-option-value={value}
          aria-selected={highlight === index} onPointerMove={() => setHighlight(index)} onClick={() => select(value)}>{label}</li>)}
      </ul>
      {(loading || matches.every(option => !option.value)) && <p role="status">{loading ? 'Searching…' : 'No matching records.'}</p>}
    </div>}
  </div>
}
