import { useRef, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Navigate, useNavigate } from 'react-router-dom'
import { DropdownMenu, Tabs } from 'radix-ui'
import { ArrowDown, ArrowUp, ChevronDown, Plus } from 'lucide-react'
import { Badge, Button, Dialog, DialogContent, DialogTrigger, ErrorState, Field, Input, LoadingState, Select, Table } from '@/components/ui'
import { api, errorMessage, manilaTimestamp } from '@/lib/account-api'
import { masterQueryKey, masterRoot, optionLabel, type MasterDefinition, type MasterDetail, type MasterMenu, type MasterPage } from '@/lib/master-data'
import { MasterRecordPanel, singular } from './master-record'
import { downloadMasterFile, MasterImportPanel } from './master-import'
import { CalculationPreview } from './master-calculation'
import './master-data.css'

const fiscalSetup = ['tax-groups', 'discount-groups', 'ewt-codes']
const groupedAreas: Record<string, string> = {
  'customer-groups': 'customers',
  'item-categories': 'items',
  'withholding-reference': 'ewt-codes',
}

export function MasterData({ base, section }: { base: string; section: string }) {
  const navigate = useNavigate()
  const menu = useQuery({ queryKey: [...masterQueryKey(base), 'menu'], queryFn: () => api<MasterMenu>(base), retry: false })
  if (menu.isPending) return <LoadingState label="Loading company master data…" />
  if (menu.isError) return <ErrorState>{errorMessage(menu.error)}</ErrorState>
  const data = menu.data
  const areas = data.definitions.filter(item => item.key !== 'custom-fields')
  const calculation = section === 'calculator'
  const withholding = section === 'withholding-reference' && areas.some(item => item.key === 'ewt-codes')
  const withholdingChoices = data.fiscalChoices.filter(choice => choice.group === 'WHT')
  const definition = areas.find(item => item.key === section) ?? areas[0]
  if (!definition) return <ErrorState>Master data is unavailable for this role.</ErrorState>
  if (section === 'custom-fields') return <Navigate to={masterRoot + '/' + definition.key} replace />
  const selected = withholding ? section : definition.key
  const area = groupedAreas[selected] ?? selected
  const sections = areas.filter(item => item.key === area || groupedAreas[item.key] === area)
    .map(item => ({ key: item.key, label: item.label }))
  if (area === 'ewt-codes') sections.push({ key: 'withholding-reference', label: 'Withholding references' })
  const content = withholding ? <section className="master-panel"><h2>Withholding Tax</h2>
    <p>Use these references to review transactions where withholding may apply.</p>
    {withholdingChoices.length > 0 ? <ul>{withholdingChoices.map(choice => <li key={choice.id}>
      <strong>{choice.label}{choice.rate != null ? ' · ' + choice.rate + '%' : ''}</strong> {choice.note} {choice.source && <a className="text-link" href={choice.source}
        target="_blank" rel="noreferrer">Official source</a>}
    </li>)}</ul> : <p>There are no published withholding references.</p>}
    <p>Confirm the payer, payment type and applicable rate. Special categories have their own rates.</p>
  </section>
    : calculation ? data.canCalculate ? <CalculationPreview key={base} base={base} /> : <ErrorState>Calculation preview is unavailable for this role.</ErrorState>
    : <Records key={base + definition.key} base={base} menu={data} definition={definition} />
  return <div className="master-stack">
    <div className="master-navigation">
      <Field id="master-area" label="Master data area"><Select id="master-area" value={calculation ? section : area}
        onChange={event => navigate(masterRoot + '/' + event.target.value)}>
        <optgroup label="Company records">{areas.filter(item => !fiscalSetup.includes(item.key) &&
          !groupedAreas[item.key] && (item.key !== 'dimensions' || area === 'dimensions')).map(item =>
          <option key={item.key} value={item.key}>{item.label}</option>)}</optgroup>
        <optgroup label="Philippine tax and discount setup">{areas.filter(item => fiscalSetup.includes(item.key)).map(item =>
          <option key={item.key} value={item.key}>{item.label}</option>)}
        </optgroup>
        {data.canCalculate && <option value="calculator">Calculation Preview</option>}
      </Select></Field>
    </div>
    {!calculation && sections.length > 1 ? <Tabs.Root className="master-tab-panel" value={selected}
      onValueChange={value => navigate(masterRoot + '/' + value)}>
      <Tabs.List className="master-area-tabs" aria-label={sections[0].label}>
        {sections.map(item => <Tabs.Trigger key={item.key} value={item.key}>{item.label}</Tabs.Trigger>)}
      </Tabs.List>
      {sections.map(item => <Tabs.Content key={item.key} value={item.key}>{selected === item.key && content}</Tabs.Content>)}
    </Tabs.Root> : content}
  </div>
}

type SortKey = 'code' | 'name' | 'active' | 'updatedAt'

export function Records({ base, menu, definition }: { base: string; menu: MasterMenu; definition: MasterDefinition }) {
  const client = useQueryClient()
  const [search, setSearch] = useState('')
  const [status, setStatus] = useState('')
  const [filter, setFilter] = useState('')
  const [page, setPage] = useState(1)
  const [sort, setSort] = useState<{ key: SortKey; descending: boolean }>({ key: 'code', descending: false })
  const [selected, select] = useState('')
  const [mode, setMode] = useState<'' | 'view' | 'edit' | 'create' | 'import'>('')
  const [importBusy, setImportBusy] = useState(false)
  const [notice, setNotice] = useState('')
  const [downloadError, setDownloadError] = useState('')
  const path = base + '/' + definition.key
  const params = new URLSearchParams({ q: search, sort: sort.key, descending: String(sort.descending), page: String(page) })
  if (status) params.set('active', status)
  if (filter) params.set('filter', filter)
  const list = useQuery({ queryKey: [...masterQueryKey(base), 'list', definition.key, params.toString()],
    queryFn: () => api<MasterPage>(path + '?' + params), retry: false })
  const detail = useQuery({ queryKey: [...masterQueryKey(base), 'record', definition.key, selected],
    queryFn: () => api<MasterDetail>(path + '/' + selected), enabled: !!selected && (mode === 'view' || mode === 'edit'), retry: false })
  const includesPhp = definition.key === 'currencies' && status !== 'false' &&
    ['php', 'philippine peso'].some(value => value.includes(search.trim().toLowerCase()))
  const showPhp = includesPhp && page === 1
  const filterField = definition.fields.find(field => field.type === 'choice')
  const opener = useRef<HTMLElement | null>(null)
  const transferTrigger = useRef<HTMLButtonElement>(null)
  const modalOpen = mode !== ''
  function open(next: typeof mode, id = '') {
    if (next === 'import') opener.current = transferTrigger.current
    else if (!modalOpen && next && document.activeElement instanceof HTMLElement) opener.current = document.activeElement
    setNotice(''); select(id); setMode(next)
  }
  function order(key: SortKey) { setSort(prior => ({ key, descending: prior.key === key && !prior.descending })); setPage(1) }
  async function refreshed(message: string) {
    await client.invalidateQueries({ queryKey: masterQueryKey(base) })
    setNotice(message)
  }
  async function download(format: 'csv' | 'xlsx') {
    setDownloadError('')
    try {
      await downloadMasterFile(path, format, 'export')
    } catch (failure) {
      setDownloadError(errorMessage(failure))
    }
  }

  return <div className="master-stack">
    {notice && <p className="master-notice" role="status">{notice}</p>}
    {downloadError && <ErrorState>{downloadError}</ErrorState>}
    <section className="master-panel" aria-labelledby="master-list-heading">
      <div className="master-toolbar"><div><h2 id="master-list-heading">{definition.label}</h2>
        {list.data && <p>{list.data.total + Number(includesPhp)} {list.data.total + Number(includesPhp) === 1 ? 'record' : 'records'}</p>}</div>
        <div className="master-actions">
          {definition.canWrite && <Button type="button" onClick={() => open('create')}><Plus size={16} aria-hidden="true" /> Add {singular(definition.label)}</Button>}
          {['customers', 'items'].includes(definition.key) && <AddCustomField base={base} menu={menu} recordTypes={[definition.key]} />}
          {(definition.canImport || definition.canExport) && <DropdownMenu.Root modal={false}>
            <DropdownMenu.Trigger asChild>
              <Button ref={transferTrigger} type="button" variant="light">Import &amp; Export <ChevronDown size={16} aria-hidden="true" /></Button>
            </DropdownMenu.Trigger>
            <DropdownMenu.Portal>
              <DropdownMenu.Content className="master-transfer-menu" align="end" sideOffset={4}
                onCloseAutoFocus={event => { if (mode === 'import') event.preventDefault() }}>
                {definition.canImport && <DropdownMenu.Item className="master-transfer-item" onSelect={() => open('import')}>Import</DropdownMenu.Item>}
                {definition.canExport && <>
                  <DropdownMenu.Item className="master-transfer-item" onSelect={() => void download('csv')}>Export CSV</DropdownMenu.Item>
                  <DropdownMenu.Item className="master-transfer-item" onSelect={() => void download('xlsx')}>Export Excel</DropdownMenu.Item>
                </>}
              </DropdownMenu.Content>
            </DropdownMenu.Portal>
          </DropdownMenu.Root>}
        </div>
      </div>
      <div className="master-filters">
        <Field id="master-search" label="Search by code or name"><Input id="master-search" type="search" value={search} maxLength={120}
          onChange={event => { setPage(1); setSearch(event.target.value) }} /></Field>
        <Field id="master-status" label="Record status"><Select id="master-status" value={status} onChange={event => { setPage(1); setStatus(event.target.value) }}>
          <option value="">All statuses</option><option value="true">Active</option><option value="false">Inactive</option>
        </Select></Field>
        {filterField && <Field id="master-filter" label={filterField.label}><Select id="master-filter" value={filter} onChange={event => {
          setPage(1); setFilter(event.target.value)
        }}><option value="">All</option>{filterField.choices?.map(item => <option key={item} value={item}>{optionLabel(item)}</option>)}</Select></Field>}
      </div>
      {list.isPending ? <LoadingState label="Loading records…" /> : list.isError ? <ErrorState>{errorMessage(list.error)}</ErrorState>
        : list.data.items.length || showPhp ? <>
          <div className="master-table" role="region" aria-label={definition.label + ' table'} tabIndex={0}>
            <Table aria-label={definition.label}><thead><tr>
              {([['code', 'Code'], ['name', 'Name'], ['active', 'Status'], ['updatedAt', 'Updated']] as [SortKey, string][]).map(([key, title]) =>
                <th key={key} scope="col" aria-sort={sort.key === key ? sort.descending ? 'descending' : 'ascending' : 'none'}>
                  <button type="button" className="master-sort" onClick={() => order(key)}>{title}
                    {sort.key === key && (sort.descending ? <ArrowDown size={14} /> : <ArrowUp size={14} />)}</button></th>)}
              {definition.effective && <th scope="col">Rule status</th>}
            </tr></thead><tbody>
            {showPhp && <tr><td>PHP</td><td>Philippine Peso</td><td><Badge tone="success">Active · Built-in default</Badge></td><td>—</td></tr>}
            {list.data.items.map(row => <tr key={row.id}>
              <td>{row.code}</td><td><button className="text-link" type="button" onClick={() => open('view', row.id)}>{row.name}</button></td>
              <td><Badge tone={row.active ? 'success' : 'neutral'}>{row.active ? 'Active' : 'Inactive'}</Badge></td>
              <td>{manilaTimestamp.format(new Date(row.updatedAt))}</td>
              {definition.effective && <td><Badge tone={row.verificationStatus === 'AuthorizedForPreview' || row.verificationStatus === 'Commercial' ? 'success' : 'warning'}>
                {optionLabel(row.verificationStatus ?? 'Unverified')}</Badge></td>}
            </tr>)}</tbody></Table>
          </div>
          {list.data.total > list.data.pageSize && <div className="master-actions" aria-label="Record pages">
            <Button type="button" variant="light" disabled={page === 1} onClick={() => setPage(page - 1)}>Previous</Button>
            <span>Page {page} of {Math.ceil(list.data.total / list.data.pageSize)}</span>
            <Button type="button" variant="light" disabled={page * list.data.pageSize >= list.data.total} onClick={() => setPage(page + 1)}>Next</Button>
          </div>}
        </> : <p>{search || status || filter ? 'No records match these filters.' : 'There are no records in this company.'}</p>}
    </section>
    <Dialog open={modalOpen} onOpenChange={active => { if (!active && !importBusy) open('') }}>
      <DialogContent className="master-record-dialog" title={mode === 'import' ? 'Import records' : mode === 'create' ? 'New ' + singular(definition.label)
        : detail.data?.record.name ?? singular(definition.label)} description={detail.data?.record.code ?? definition.label}
        onCloseAutoFocus={event => { event.preventDefault(); opener.current?.focus() }}>
        {mode === 'import' ? <MasterImportPanel path={path} inDialog onBusyChange={setImportBusy}
          close={() => open('')} saved={async message => { open(''); await refreshed(message) }} />
          : mode === 'create' || detail.data
          ? <MasterRecordPanel key={mode + selected + (detail.data?.record.revision ?? '')} initial={mode === 'create' ? undefined : detail.data?.record}
            history={mode === 'create' ? undefined : detail.data?.history} definition={definition} menu={menu} base={base} editing={mode !== 'view'}
            startEdit={() => setMode('edit')} close={() => open('')} saved={async (record, message) => { open('view', record.id); await refreshed(message) }} />
          : detail.isError ? <ErrorState>{errorMessage(detail.error)}</ErrorState> : <LoadingState label="Loading record…" />}
      </DialogContent>
    </Dialog>
  </div>
}

export function AddCustomField({ base, menu, recordTypes }: { base: string; menu: MasterMenu; recordTypes: string[] }) {
  const client = useQueryClient()
  const [open, setOpen] = useState(false)
  const definition = menu.definitions.find(item => item.key === 'custom-fields' && item.canWrite)
  if (!definition) return null
  return <Dialog open={open} onOpenChange={setOpen}>
    <DialogTrigger asChild><Button type="button" variant="light"><Plus size={16} aria-hidden="true" /> Add custom field</Button></DialogTrigger>
    <DialogContent className="master-record-dialog" title="Add custom field" description="Use this field as a column in detailed reports.">
      <MasterRecordPanel definition={definition} menu={menu} base={base} editing initialValues={{ recordTypes: [recordTypes[0]], displayOrder: '0' }}
        allowedRecordTypes={recordTypes} startEdit={() => {}} close={() => setOpen(false)}
        saved={async () => { await client.invalidateQueries({ queryKey: masterQueryKey(base) }); setOpen(false) }} />
    </DialogContent>
  </Dialog>
}

