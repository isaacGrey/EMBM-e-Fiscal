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
      description: numbering.isSuccess && missing.length ? 'Publish an effective series for ' + missing.join(', ') + ' for the entry branch.' :
        'Review the effective dates and branches for all three document types.' },
    { title: 'Customers, items and tax rules', path: 'master-data', status: 'Review',
      description: 'Set customer recipient emails, products or services, tax groups, discounts and withholding references.',
      permission: 'MasterData.View' },
    { title: 'Accounting and e-commerce connections', path: 'integrations/marketplace', status: 'Optional',
      description: 'Connect an available integration for your company, or use eFiscal standalone.' },
    { title: 'PTI and other BIR authorization evidence', path: 'regulatory-authorizations', status: 'Review required',
      description: 'Record the Permit to Issue Electronic Invoice for the applicable branches and submit supporting evidence. Review EIS certification and other permits that apply.',
      permission: 'Regulatory.Evidence.View' },
  ]
  return <div className="workspace-stack">
    <Card className="workspace-card"><h2>Company setup</h2><p>{details.company.registeredName}</p></Card>
    {canViewInvoice && <Card className="workspace-card workspace-stack">
      <h3>Sales transactions</h3>
      {invoice.data?.canWrite && <p>{invoice.data.canCommit
        ? `${invoice.data.availableCredits ?? 0} Save & Send credits available for this subscriber.`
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
    <div className="transaction-choices">{tasks.filter(task => !task.permission || grants.includes(task.permission)).map(task =>
      <Card className="workspace-card transaction-choice" key={task.path}>
        <h3>{task.title}</h3><Badge>{task.status}</Badge><p>{task.description}</p>
        <Link className="text-link" to={'/portal/client/' + task.path}>Open {task.title}</Link>
      </Card>)}</div>
  </div>
}
