import { Card } from '@/components/ui'
import type { ConnectorCard } from '@/lib/connect-api'

const instructions: Record<string, string[]> = {
  accountingsuite: [
    'Identify the AccountingSuite edition and the infobase that belongs to this eFiscal company.',
    'After approval, have your AccountingSuite administrator prepare an authorized OData publication. Register the Windows bridge in eFiscal and enter database credentials on the Windows host.',
    'Bind the verified database, match its customer, item, unit, tax and branch references, then verify a test posting and its AccountingSuite record before you enable synchronization.',
  ],
  tiktok: [
    'Identify your Philippine TikTok Shop in Seller Center and confirm who can authorize apps for the shop.',
    'For an approved pilot, authorize the eFiscal app for the assigned Development Shop and complete setup with EMBM through the local secret provider.',
    'Open the seller sales dashboard and check an order and a refund against Seller Center before relying on scheduled sync.',
  ],
  shopee: [
    'Identify your Philippine Shopee seller account and the eFiscal company that issues its invoices.',
    'For an approved pilot, authorize the assigned Shopee test shop for Orders and Returns. Complete token setup with EMBM through the local secret provider.',
    'Verify an order and refund in the seller sales dashboard. Use the order’s external reference on the invoice so eFiscal can link the refund for Credit Memo review.',
  ],
  lazada: [
    'Identify your Philippine Lazada Seller Center shop and confirm who can authorize apps for it.',
    'For an approved pilot, use the assigned test app and its registered HTTPS callback. Open Lazada authorization from eFiscal and sign in on Lazada.',
    'Paste the returned callback URL in the masked eFiscal field and exchange the code. Verify the seller ID and expiry in the portal.',
  ],
  'myob-business': ['Confirm the MYOB Business edition and the company file administrator. EMBM will confirm the supported authorization and reference mapping before provisioning.'],
  'myob-accountright-online': ['Identify the online AccountRight company file and its administrator. Use the approved MYOB sign-in flow once EMBM confirms eligibility for that edition.'],
  'myob-accountright-desktop': ['Record the installed AccountRight version and identify its Windows host. EMBM will confirm the supported desktop adapter before setup.'],
  qbd: ['Identify the QuickBooks Desktop edition, company file and Windows host. Have a QuickBooks administrator available to review the approved Web Connector configuration.'],
  qbo: ['Identify your QuickBooks Online company and its administrator. Use the approved Intuit sign-in flow once setup is available for your company.'],
  autocount: ['Confirm your AutoCount edition, version and company database. EMBM will verify the supported desktop adapter and reference mapping before provisioning.'],
  'development-accounting': ['After approval, select the fictional company file, match the test references, run the connection test and review its result before activating.'],
  'development-commerce': ['After approval, select the fictional store, match the test references and run an order import to verify the store assignment.'],
}

export function IntegrationGuide({ item }: { item: ConnectorCard }) {
  const steps = instructions[item.code] ?? ['Confirm your provider edition and the administrator for the company file or shop.',
    'Follow the provider’s instructions after EMBM confirms the compatible edition and authorization requirements.',
    'Verify a sample record and its references before enabling any automated transfer.']
  return <Card className="workspace-card connect-stack marketplace-guide">
    <h3>How to connect {item.name}</h3>
    <ol><li>Request this integration for the current eFiscal company and wait for EMBM approval.</li>
      {steps.map(step => <li key={step}>{step}</li>)}
    </ol>
    {!!item.documentation.length && <ul className="marketplace-guide-links">{item.documentation.map((url, index) =>
      <li key={url}><a className="text-link" href={url} target="_blank" rel="noreferrer">Provider documentation{item.documentation.length > 1 ? ` ${index + 1}` : ''}</a></li>)}</ul>}
  </Card>
}
