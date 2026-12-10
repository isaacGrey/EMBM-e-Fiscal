import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { Badge, Card } from '@/components/ui'
import { api, type CompanyDetails } from '@/lib/account-api'
import type { SenderData } from '@/lib/company-configuration'
import { documentLabels, documentTypes, type DocumentType } from '@/lib/document-api'

export function CompanySetup({ base, details, grants }: { base: string; details: CompanyDetails; grants: string[] }) {
  const senderBase = base + '/configuration'
  const sender = useQuery({ queryKey: ['company-sender', senderBase], queryFn: () => api<SenderData>(senderBase + '/sender'), retry: false })
  const numbering = useQuery({ queryKey: ['fiscal-documents', base + '/documents', 'numbering'],
    queryFn: () => api<{ series: { type: DocumentType }[] }>(base + '/documents/numbering'), retry: false })
  const configured = new Set(numbering.data?.series.map(series => series.type))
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
      description: numbering.isSuccess && missing.length ? 'Set a series for ' + missing.join(', ') + '.' :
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
    <div className="transaction-choices">{tasks.filter(task => !task.permission || grants.includes(task.permission)).map(task =>
      <Card className="workspace-card transaction-choice" key={task.path}>
        <h3>{task.title}</h3><Badge>{task.status}</Badge><p>{task.description}</p>
        <Link className="text-link" to={'/portal/client/' + task.path}>Open {task.title}</Link>
      </Card>)}</div>
  </div>
}
