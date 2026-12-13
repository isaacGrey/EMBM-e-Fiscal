import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { Badge, Button, Card } from '@/components/ui'
import { api, manilaDate, type CompanyDetails } from '@/lib/account-api'
import type { SenderData } from '@/lib/company-configuration'
import { documentLabels, documentsRoot, documentTypes, type DocumentOptions, type DocumentType } from '@/lib/document-api'
import { masterRoot } from '@/lib/master-data'

export function CompanySetup({ base, details, grants, branch }: { base: string; details: CompanyDetails; grants: string[]; branch?: string }) {
  const senderBase = base + '/configuration'
  const documentsBase = base + '/documents'
  const canViewInvoice = grants.includes('Invoice.View')
  const invoice = useQuery({ queryKey: ['fiscal-documents', documentsBase, 'options', 'SalesInvoice'],
    queryFn: () => api<DocumentOptions>(documentsBase + '/SalesInvoice/options'), enabled: canViewInvoice, retry: false })
  const sender = useQuery({ queryKey: ['company-sender', senderBase], queryFn: () => api<SenderData>(senderBase + '/sender'), retry: false })
  const numbering = useQuery({ queryKey: ['fiscal-documents', documentsBase, 'numbering'],
    queryFn: () => api<{ series: { type: DocumentType; branchId: string | null; effectiveFrom: string }[] }>(documentsBase + '/numbering'), retry: false })
  const entryBranch = branch ?? invoice.data?.branches[0]?.id
  const today = manilaDate()
  const configured = new Set(numbering.data?.series.filter(series => series.effectiveFrom <= today &&
    (series.branchId === null || series.branchId === entryBranch)).map(series => series.type))
  const missing = documentTypes.filter(type => !configured.has(type)).map(type => documentLabels[type])
  const tasks = [
    { title: 'Company details and logo', path: 'company', status: details.company.logo ? 'Logo saved' : 'Logo optional',
      description: 'Review the registered business name, trading name, address, contact email and logo.' },
    { title: 'Taxpayer registration and branches', path: 'taxpayer', status: details.taxpayer.verificationStatus === 'Verified' ? 'Verified' : 'Review details',
      description: 'Confirm your TIN, VAT registration, registered RDO and supporting documents.' },
    { title: 'SMTP and sender test', path: 'delivery', status: sender.isError ? 'Status unavailable' : sender.isPending ? 'Checking' :
      sender.data.localSenderReady ? 'Development mailbox ready' : sender.data.profile ? 'Awaiting provider authorization' : 'Set up sender',
      description: 'Set the company sender address and SMTP settings. Use the available email test to check delivery.' },
    { title: 'Automatic numbering', path: 'documents/numbering', status: numbering.isError ? 'Status unavailable' :
      numbering.isPending ? 'Checking' : missing.length ? 'Series needed' : 'Series recorded',
      description: numbering.isSuccess && missing.length ? 'Ask EMBM to set an effective series for ' + missing.join(', ') + ' for the entry branch.' :
        'Review the effective dates and branches for all three document types.' },
    { title: 'Customers', path: 'master-data/customers', status: 'Set up',
      description: 'Upload customer records and the email addresses that receive invoices.', permission: 'Customers.View' },
    { title: 'Items and services', path: 'master-data/items', status: 'Set up',
      description: 'Upload the item list with units, pricing, and default rules.', permission: 'Items.View' },
    { title: 'Chart of accounts', path: 'master-data/accounts', status: 'Set up',
      description: 'Upload the accounting account codes for this company.', permission: 'Accounts.View' },
    { title: 'Tax groups and classifications', path: 'master-data/tax-groups', status: 'Review',
      description: 'Review published VAT choices and set up company tax groups.', permission: 'TaxGroups.View' },
    { title: 'Withholding tax', path: 'master-data/withholding-reference', status: 'Review',
      description: 'Review withholding references and applicable company rules.', permission: 'TaxGroups.View' },
    { title: 'Discount groups', path: 'master-data/discount-groups', status: 'Review',
      description: 'Choose published discounts and set up company discount groups.', permission: 'DiscountGroups.View' },
    { title: 'Accounting and e-commerce connections', path: 'integrations/marketplace', status: 'Optional',
      description: 'Connect an available integration for your company, or use eFiscal standalone.' },
    { title: 'PTI and other BIR authorization evidence', path: 'regulatory-authorizations', status: 'Review required',
      description: 'Record the Permit to Issue Electronic Invoice for the applicable branches and submit supporting evidence. Review EIS certification and other permits that apply.',
      permission: 'Regulatory.Evidence.View' },
  ]
  const setupGroups = [
    { title: 'Company and numbering', paths: ['company', 'taxpayer', 'documents/numbering', 'regulatory-authorizations'] },
    { title: 'Lists and classifications', paths: ['master-data/customers', 'master-data/items', 'master-data/accounts',
      'master-data/tax-groups', 'master-data/withholding-reference', 'master-data/discount-groups'] },
    { title: 'Connections', paths: ['integrations/marketplace'] },
  ]
  return <div className="workspace-stack">
    <Card className="workspace-card"><h2>Company setup</h2><p>{details.company.registeredName}</p></Card>
    <Card className="workspace-card"><h3>{tasks[2].title}</h3><Badge>{tasks[2].status}</Badge><p>{tasks[2].description}</p>
      <Button asChild><Link to="/portal/client/delivery">Open SMTP and sender test</Link></Button></Card>
    {canViewInvoice && <Card className="workspace-card workspace-stack">
      <h3>Sales transactions</h3>
      {invoice.data?.canWrite && <p>{invoice.data.canCommit
        ? (invoice.data.billingChargePhp === null ? `${invoice.data.availableCredits ?? 0} Save & Send credits available for this subscriber.`
          : 'Sales Invoices use Pay as you go.')
        : 'Sales Invoice preview is available. Production issuance requires verified authorizations.'}</p>}
      <div className="access-actions">
        {invoice.data?.canWrite && <Button asChild><Link to={documentsRoot + '/SalesInvoice/new'}>New Sales Invoice</Link></Button>}
        <Link className="text-link" to={documentsRoot}>Open transaction types</Link>
      </div>
      {grants.includes('MasterData.View') && <div className="access-actions" aria-label="Transaction master data">
        <Link className="text-link" to={masterRoot + '/customers'}>Customers</Link>
        <Link className="text-link" to={masterRoot + '/items'}>Items</Link>
        <Link className="text-link" to={masterRoot + '/units'}>Units of measure</Link>
        <Link className="text-link" to={masterRoot + '/tax-groups'}>Tax groups</Link>
      </div>}
    </Card>}
    {setupGroups.map(group => {
      const entries = tasks.filter(task => group.paths.includes(task.path) && (!task.permission || grants.includes(task.permission)))
      if (!entries.length) return null
      return <Card className="workspace-card workspace-stack" key={group.title}>
        <h3>{group.title}</h3>
        <dl className="workspace-definitions">{entries.map(task => <div key={task.path}>
          <dt><Link className="text-link" to={'/portal/client/' + task.path}>Open {task.title}</Link></dt>
          <dd>{task.status}</dd>
        </div>)}</dl>
      </Card>
    })}
  </div>
}
