import { useEffect, useRef, useState, type KeyboardEvent } from 'react'
import { ChevronDown } from 'lucide-react'
import { Popover } from 'radix-ui'
import { Button, Input } from './ui'
import './search-dropdown.css'

type Option = { value: string; label: string; description?: string; disabled?: boolean }

export function SearchDropdown({ id, label, options, value, emptyLabel = "Select an option", disabled, required, loading, onSearch, choose }: {
  id: string; label: string; options: Option[]; value: string; emptyLabel?: string; disabled?: boolean; required?: boolean; loading?: boolean; onSearch: (search: string) => void; choose: (value: string) => void
}) {
  const [open, setOpen] = useState(false)
  const [search, setSearch] = useState('')
  const [highlight, setHighlight] = useState(0)
  const trigger = useRef<HTMLButtonElement>(null)
  const list = id + '-search-results'

  useEffect(() => {
    if (open && !loading) document.getElementById(list + '-' + highlight)?.scrollIntoView({ block: 'nearest' })
  }, [open, highlight, list, loading])

  function close() {
    setOpen(false)
    trigger.current?.focus()
  }
  const selected = options.find(option => option.value === value)
  const term = search.trim().toLowerCase()
  const matches: Option[] = [...(required ? [] : [{ value: '', label: emptyLabel }]), ...options.filter(option =>
    !term || option.label.toLowerCase().includes(term) || option.description?.toLowerCase().includes(term))]
  function select(value: string) { choose(value); close() }
  function changeOpen(next: boolean) {
    if (next) { setSearch(''); onSearch(''); setHighlight(0) }
    setOpen(next)
  }
  function onKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    if (event.nativeEvent.isComposing) return
    if (event.key === 'Tab') { setOpen(false); return }
    const keys = ['ArrowDown', 'ArrowUp', 'Escape', 'Enter']
    if (!keys.includes(event.key)) return
    event.preventDefault()
    if (event.key === 'Escape') close()
    if (event.key === 'ArrowDown') setHighlight(index => Math.min(index + 1, Math.max(matches.length - 1, 0)))
    if (event.key === 'ArrowUp') setHighlight(index => Math.max(index - 1, 0))
    if (event.key === 'Enter' && !loading && matches[highlight] && !matches[highlight].disabled) select(matches[highlight].value)
  }

  return <Popover.Root open={open} onOpenChange={changeOpen}>
    <Popover.Trigger asChild><Button id={id} ref={trigger} type="button" className="record-search-trigger" variant="light" aria-label={label}
      data-selected-value={value} disabled={disabled} title={selected?.description} aria-haspopup="listbox" aria-expanded={open} aria-controls={open ? list : undefined}
      onKeyDown={event => {
        if (!open && (event.key === 'ArrowDown' || event.key === 'ArrowUp')) { event.preventDefault(); changeOpen(true) }
      }}>
      <span>{selected?.label ?? emptyLabel}</span><ChevronDown size={16} aria-hidden="true" />
    </Button></Popover.Trigger>
    <Popover.Portal container={trigger.current?.closest<HTMLElement>('[role="dialog"]') ?? undefined}>
      <Popover.Content className="record-search-menu" align="start" sideOffset={6} collisionPadding={12}>
      <Input type="search" autoFocus role="combobox" aria-label={'Find ' + label.toLowerCase()} aria-expanded="true"
        aria-autocomplete="list" aria-controls={list} aria-activedescendant={!loading && matches[highlight] ? list + '-' + highlight : undefined}
        value={search} maxLength={120} placeholder="Search by code or name" onKeyDown={onKeyDown} onChange={event => {
          setSearch(event.target.value); setHighlight(0); onSearch(event.target.value)
        }} />
      <ul id={list} role="listbox" aria-label={label + ' results'} aria-busy={loading}>
        {!loading && matches.map(({ value, label, description }, index) => <li key={value} id={list + '-' + index} role="option" data-option-value={value} title={description}
          aria-selected={highlight === index} aria-disabled={matches[index].disabled} onPointerMove={() => setHighlight(index)}
          onClick={() => { if (!matches[index].disabled) select(value) }}>{label}</li>)}
      </ul>
      {(loading || matches.every(option => !option.value)) && <p role="status">{loading ? 'Searching…' : 'No matching records.'}</p>}
      </Popover.Content>
    </Popover.Portal>
  </Popover.Root>
}
