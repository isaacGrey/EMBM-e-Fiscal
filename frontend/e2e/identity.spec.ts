import { chooseSearchOption } from './search-option'
import { execFileSync } from 'node:child_process'
import { randomUUID } from 'node:crypto'
import { mkdir, readdir, readFile, writeFile } from 'node:fs/promises'
import { join, resolve } from 'node:path'
import { expect, test, type Page } from '@playwright/test'

const mailbox = process.env.EFISCAL_DEV_MAILBOX
const fixtureDatabase = process.env.ConnectionStrings__Efiscal
const fixtureApi = () => process.env.EFISCAL_FIXTURE_API ?? resolve('../backend/Embm.EFiscal.Api/bin/Release/net10.0/Embm.EFiscal.Api.dll')
const suffix = () => randomUUID().slice(0, 10)

async function emailLink(email: string, subject: string) {
  async function search() {
    const names = (await readdir(mailbox!).catch(() => [])).filter(name => name.endsWith('.json')).sort().reverse()
    for (const name of names) {
      const data = JSON.parse(await readFile(join(mailbox!, name), 'utf8'))
      if (data.recipient === email && data.subject === subject) return String(subject === 'Reset your password' ? data.body : data.url)
    }
    return ''
  }
  await expect.poll(search).not.toBe('')
  return search()
}

async function capture(page: Page, name: string) {
  await page.evaluate(() => document.fonts.ready.then(() => undefined))
  const viewport = page.viewportSize()!
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(viewport.width)
  const destination = process.env.EFISCAL_SCREENSHOTS
  if (!destination) return
  await mkdir(destination, { recursive: true })
  await page.screenshot({ path: join(destination, name + '.png'), fullPage: true, animations: 'disabled' })
}

async function signIn(page: Page, email: string, password: string) {
  await page.goto('/sign-in')
  await page.getByLabel('Email address').fill(email)
  await page.getByLabel('Password', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Sign In', exact: true }).click()
  await expect(page).toHaveURL(/\/portal\/client$/)
}

async function register(page: Page, email: string, password: string, classification: 'b2b' | 'b2c') {
  await page.goto('/pricing?billing=annual')
  await page.getByRole('link', { name: 'Select Plan: Business', exact: true }).click()
  await expect(page).toHaveURL(/plan=business&billing=annual/)
  await page.getByLabel('Subscriber classification').selectOption(classification)
  await page.getByLabel('Full name').fill('Synthetic Subscriber')
  if (classification === 'b2b') await page.getByLabel('Business name').fill('Synthetic Invoicing Company')
  else await expect(page.getByLabel('Business name')).toHaveCount(0)
  await page.getByLabel('Email address').fill(email)
  await page.getByLabel('Mobile number').fill('09000000000')
  await page.getByLabel('Password', { exact: true }).fill(password)
  await page.getByLabel('Confirm password', { exact: true }).fill(password)
  await page.getByRole('checkbox', { name: /acknowledge the development terms/ }).check()
  await page.getByRole('checkbox', { name: /acknowledge the development privacy/ }).check()
  await expect(page.getByLabel(/RDO|TIN/)).toHaveCount(0)
  await page.getByRole('button', { name: 'Create Account' }).click()
  await expect(page.getByRole('heading', { name: 'Check your email' })).toBeVisible()
  await page.goto(await emailLink(email, 'Verify your email'))
  await page.getByRole('button', { name: 'Verify email' }).click()
  await expect(page.getByRole('heading', { name: 'Email verified' })).toBeVisible()
  await signIn(page, email, password)
  await expect(page.getByText('Pending Payment', { exact: true })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Add Company File' })).toHaveCount(0)
  expect(await page.evaluate(() => [localStorage.length, sessionStorage.length])).toEqual([0, 0])
}

async function showWorkspaceNavigation(page: Page) {
  const menu = page.getByRole('button', { name: /^(Show|Hide) navigation$/ })
  if (await menu.getAttribute('aria-expanded') === 'false') await menu.click()
}

async function workspaceLink(page: Page, name: string, group?: string) {
  if (['Sales Invoices', 'Credit Memos', 'Sales Orders'].includes(name)) group = 'Sales'
  await showWorkspaceNavigation(page)
  const navigation = page.getByRole('navigation', { name: 'Client workspace', exact: true })
  if (group) {
    const toggle = navigation.getByRole('button', { name: group, exact: true })
    if (await toggle.getAttribute('aria-expanded') === 'false') await toggle.click()
    if (!(await navigation.getByRole('link', { name, exact: true }).isVisible()))
      await navigation.locator('summary:visible').filter({ hasText: 'More tools' }).click()
  }
  await navigation.getByRole('link', { name, exact: true }).click()
}

async function approveMarketplaceIntegration(client: Page, connector: string) {
  const vendorEmail = process.env.EFISCAL_PHASE7_VENDOR_EMAIL
  const vendorPassword = process.env.EFISCAL_PHASE7_VENDOR_PASSWORD
  test.skip(!vendorEmail || !vendorPassword, 'Integration approval requires the local vendor fixture.')
  const { active } = await (await client.request.get('/api/workspace')).json()
  const root = `/api/workspace/${active.subscriberId}/companies/${active.companyId}/connect`
  const token = (await (await client.request.get('/api/auth/csrf')).json()).token
  const request = await client.request.post(root + '/catalog/' + connector + '/request', { headers: { 'X-EFiscal-CSRF': token } })
  expect(request.ok(), await request.text()).toBeTruthy()
  const { id, status } = await request.json()
  if (status === 'Approved') return
  const context = await client.context().browser()!.newContext({ baseURL: new URL(client.url()).origin })
  try {
    const vendor = await context.newPage()
    await vendor.goto('/admin/sign-in')
    await vendor.getByLabel('Administrator email').fill(vendorEmail!)
    await vendor.getByLabel('Password', { exact: true }).fill(vendorPassword!)
    await vendor.getByRole('button', { name: 'Sign In', exact: true }).click()
    await expect(vendor).toHaveURL(/\/portal\/admin$/)
    const queue = '/api/vendor/onboarding/integration-requests'
    const { items } = await (await vendor.request.get(queue)).json()
    const row = items.find((record: { id: string }) => record.id === id)
    expect(row).toBeDefined()
    const csrf = (await (await vendor.request.get('/api/auth/csrf')).json()).token
    const result = await vendor.request.post(queue + '/' + id + '/decision', { headers: { 'X-EFiscal-CSRF': csrf },
      data: { status: 'Approved', requestedAt: row.requestedAt } })
    expect(result.status(), await result.text()).toBe(204)
  } finally { await context.close() }
}

async function createCompany(client: Page, code: string, name: string, screenshot?: string, administratorEmail?: string) {
  const vendorEmail = process.env.EFISCAL_PHASE7_VENDOR_EMAIL
  const vendorPassword = process.env.EFISCAL_PHASE7_VENDOR_PASSWORD
  test.skip(!vendorEmail || !vendorPassword, 'Company setup requires the local vendor onboarding fixture.')
  const { email } = await (await client.request.get('/api/auth/me')).json()
  const context = await client.context().browser()!.newContext({ baseURL: new URL(client.url()).origin, viewport: client.viewportSize()! })
  try {
    const page = await context.newPage()
    await page.goto('/admin/sign-in')
    await page.getByLabel('Administrator email').fill(vendorEmail!)
    await page.getByLabel('Password', { exact: true }).fill(vendorPassword!)
    await page.getByRole('button', { name: 'Sign In', exact: true }).click()
    if (screenshot) {
      await expect(page.getByRole('heading', { name: 'Dashboard', exact: true })).toBeVisible()
      await expect(page.getByRole('navigation', { name: 'Super Admin workspaces' }).getByRole('link', { name: 'Connection Requests', exact: true })).toBeVisible()
      await expect(page.getByRole('link', { name: 'API Integrations', exact: true })).toBeVisible()
      await page.getByLabel('Onboarding period').selectOption('7')
      await expect(page.getByRole('heading', { name: 'Onboarding activity by Manila date' })).toBeVisible()
      await expect(page.getByRole('heading', { name: 'Connections by status' })).toBeVisible()
      await capture(page, screenshot + '-dashboard')
      await page.getByRole('link', { name: 'Fiscal Defaults', exact: true }).click()
      await expect(page.getByRole('group', { name: 'Value-added tax' }).getByRole('checkbox').first()).toBeChecked()
      await page.getByRole('tab', { name: 'Invoice template' }).click()
      await expect(page.getByRole('heading', { name: 'Default Sales Invoice template' })).toBeVisible()
      await page.getByLabel('PDF paper size').selectOption('Letter')
      await page.getByText('Insert document fields', { exact: true }).click()
      await page.getByRole('button', { name: 'Amount Due', exact: true }).dragTo(page.getByLabel('Invoice note', { exact: true }))
      await expect(page.getByLabel('Invoice note', { exact: true })).toHaveValue(/\{\{AmountDue\}\}/)
      await page.getByRole('button', { name: 'Preview PDF' }).click()
      await expect(page.getByRole('link', { name: 'Download sample PDF' })).toBeVisible()
      await expect(page.getByRole('button', { name: 'Publish defaults' })).toBeEnabled()
      await capture(page, screenshot + '-fiscal-defaults')
    }
    await page.getByRole('navigation', { name: 'Super Admin workspaces' }).getByRole('link', { name: 'Companies', exact: true }).click()
    await page.getByLabel('Account owner email').fill(email)
    await page.getByRole('button', { name: 'Find subscriber' }).click()
    await expect(page.getByLabel('Subscriber', { exact: true }).locator('option')).toHaveCount(2)
    await page.getByLabel('Subscriber', { exact: true }).selectOption({ index: 1 })
    await page.getByLabel('Company File Code').fill(code)
    await page.getByLabel('Registered Business Name').fill(name)
    await page.getByLabel('Business Classification').fill('Corporation')
    await page.getByLabel('Registered Address').fill('Synthetic development address')
    await page.getByLabel('Business Email').fill('office@example.test')
    await page.getByLabel('Contact Number').fill('09000000000')
    if (screenshot) {
      const logo = page.getByLabel('Company logo (PNG)')
      const encoded = await page.evaluate(() => {
        const canvas = document.createElement('canvas')
        canvas.width = 1600
        canvas.height = 1600
        return canvas.toDataURL('image/png').split(',')[1]
      })
      const buffer = Buffer.from(encoded, 'base64')
      expect(buffer.length).toBeLessThanOrEqual(65_536)
      const oversized = Buffer.from(buffer)
      oversized.writeUInt32BE(1601, 16)
      await logo.setInputFiles({ name: 'oversized.png', mimeType: 'image/png', buffer: oversized })
      await expect(page.getByText(/This logo is 1601 × 1600 px/)).toBeVisible()
      await expect(page.getByRole('button', { name: 'Continue' })).toBeDisabled()
      await logo.setInputFiles({ name: 'synthetic-logo.png', mimeType: 'image/png', buffer })
      await expect(page.getByRole('img', { name: 'Company logo preview' })).toBeVisible()
      await expect(page.getByText('1600 × 1600 px', { exact: true })).toBeVisible()
    }
    await page.getByRole('button', { name: 'Continue' }).click()
    await page.getByLabel('Registered TIN').fill('000000000')
    await page.getByLabel('VAT Registration Status').selectOption('VAT')
    await page.getByLabel('Registered RDO', { exact: true }).selectOption('001')
    if (screenshot) await capture(page, screenshot)
    await page.getByRole('button', { name: 'Continue' }).click()
    await page.getByLabel('Branch Code').fill('HQ')
    await page.getByLabel('Registered Branch Name').fill('Synthetic Head Office')
    await page.getByLabel('Branch Address').fill('Synthetic head office address')
    await page.getByRole('button', { name: 'Continue' }).click()
    await expect(page.getByRole('heading', { name: 'Review', exact: true, level: 2 })).toBeVisible()
    await expect(page.getByLabel('Sales Invoice prefix')).toHaveValue('SI-')
    await page.getByLabel('Numbering effective date').fill('2026-01-01')
    await page.getByRole('button', { name: 'Continue' }).click()
    await page.getByRole('button', { name: 'Complete Company Setup' }).click()
    await expect(page.getByRole('status').filter({ hasText: 'Company file created.' })).toBeVisible()
    await expect(page.getByLabel('Company for invitation').locator('option:checked')).toHaveText(code + ' · ' + name)
    if (administratorEmail) {
      await page.getByLabel('Client user email').fill(administratorEmail)
      await page.getByLabel('Company role').selectOption('company-admin')
      await page.getByRole('button', { name: 'Send setup invitation' }).click()
      await expect(page.getByRole('status').filter({ hasText: 'Setup invitation created.' })).toBeVisible()
      if (screenshot) {
        await page.getByRole('link', { name: 'Client User Access', exact: true }).click()
        await page.getByLabel('Account owner email').fill(email)
        await page.getByRole('button', { name: 'Find subscriber' }).click()
        await expect(page.getByLabel('Subscriber', { exact: true }).locator('option')).toHaveCount(2)
        await page.getByLabel('Subscriber', { exact: true }).selectOption({ index: 1 })
        const row = page.getByRole('table', { name: 'Company invitations' }).getByRole('row').filter({ hasText: administratorEmail })
        await expect(row).toContainText('Pending')
        await capture(page, screenshot + '-invitations')
      }
    }
  } finally { await context.close() }
  await client.reload()
  await showWorkspaceNavigation(client)
  const picker = client.getByLabel('Company File', { exact: true })
  if (await picker.isVisible()) await picker.selectOption({ label: code + ' · ' + name })
  await expect(client.getByText(name, { exact: true }).first()).toBeVisible()
}

test.describe('PostgreSQL identity and onboarding', () => {
  test.skip(!mailbox || !fixtureDatabase, 'Set the local development mailbox and dedicated database connection.')
  test.beforeEach(async ({ request }) => {
    const catalog = await request.get('/api/billing/catalog')
    test.skip(!(await catalog.json()).checkoutAvailable, 'Enable the optional Development checkout fixture.')
  })
  test.setTimeout(100_000)

  test('vendor provisions company-specific BIR access and revocation takes effect', async ({ page, browser }, info) => {
    const vendorEmail = process.env.EFISCAL_PHASE7_VENDOR_EMAIL
    const vendorPassword = process.env.EFISCAL_PHASE7_VENDOR_PASSWORD
    test.skip(!vendorEmail || !vendorPassword || process.env.EFISCAL_LOCAL_BIR !== '1', 'Requires fictional vendor and regulator fixtures.')
    const email = 'bir-owner-' + suffix() + '@example.test'
    const password = randomUUID()
    await register(page, email, password, 'b2b')
    execFileSync('dotnet', [fixtureApi(), '--provision-dev', email], {
      env: { ...process.env, ASPNETCORE_ENVIRONMENT: 'Development' }, stdio: 'pipe',
    })
    await page.reload()
    await expect(page.getByText('Evaluation workspace · Production use not authorized', { exact: true })).toBeVisible()
    await expect(page.getByRole('heading', { name: 'Waiting for company setup' })).toBeVisible()
    const clientCsrf = (await (await page.request.get('/api/auth/csrf')).json()).token
    const denied = await page.request.post('/api/vendor/onboarding/lookup', { data: { email }, headers: { 'X-EFiscal-CSRF': clientCsrf } })
    expect(denied.status()).toBe(403)
    const name = 'Synthetic BIR company ' + suffix()
    await createCompany(page, 'BIR', name)

    const vendorContext = await browser.newContext({ viewport: page.viewportSize()! })
    const readerContext = await browser.newContext({ viewport: page.viewportSize()! })
    try {
      const vendor = await vendorContext.newPage()
      await vendor.goto('/admin/sign-in')
      await vendor.getByLabel('Administrator email').fill(vendorEmail!)
      await vendor.getByLabel('Password', { exact: true }).fill(vendorPassword!)
      await vendor.getByRole('button', { name: 'Sign In', exact: true }).click()
      await vendor.getByRole('link', { name: 'Companies', exact: true }).click()
      await vendor.getByLabel('Search Companies').fill(name)
      await vendor.getByRole('button', { name: 'Search', exact: true }).click()
      await vendor.getByRole('row', { name: new RegExp(name) }).getByRole('link', { name: 'BIR Access' }).click()
      const regulatorEmail = 'bir-reader-' + suffix() + '@example.test'
      const regulatorPassword = randomUUID()
      await vendor.getByText('Provision fictional regulator identity', { exact: true }).click()
      await vendor.getByLabel('Fictional name').fill('Fictional regulator')
      await vendor.getByLabel('Fictional email').fill(regulatorEmail)
      await vendor.getByLabel('Fixture password').fill(regulatorPassword)
      await vendor.getByRole('button', { name: 'Create identity' }).click()
      await expect(vendor.getByRole('status')).toHaveText('Fictional identity created.')
      const identity = vendor.getByLabel('Regulator identity')
      const option = identity.locator('option').filter({ hasText: regulatorEmail })
      await identity.selectOption(await option.getAttribute('value') ?? '')
      await vendor.getByLabel('Authorization reference').fill('Fictional authorization for portfolio verification')
      await vendor.getByLabel('Fictional signed authorization PDF (optional)').setInputFiles({
        name: 'fictional-authorization.pdf', mimeType: 'application/pdf', buffer: Buffer.from('%PDF-1.4\n% Fictional grant\n%%EOF'),
      })
      const expiration = new Date(Date.now() + 86400_000).toISOString().slice(0, 16)
      await vendor.getByLabel('Expires at').fill(expiration)
      await vendor.getByRole('checkbox', { name: 'company', exact: true }).check()
      await vendor.getByRole('checkbox', { name: 'users', exact: true }).check()
      await vendor.getByRole('button', { name: 'Assign access' }).click()
      await expect(vendor.getByRole('status')).toHaveText('Company assignment recorded.')
      await expect(vendor.getByRole('region', { name: 'BIR assignment history' })).toContainText('RDO 001')
      const download = vendor.waitForEvent('download')
      await vendor.getByRole('link', { name: 'Download fictional-authorization.pdf' }).click()
      expect((await download).suggestedFilename()).toBe('fictional-authorization.pdf')
      await capture(vendor, info.project.name + '-vendor-bir-access')

      const reader = await readerContext.newPage()
      await reader.goto('/bir/sign-in')
      await reader.getByLabel('Synthetic regulator email').fill(regulatorEmail)
      await reader.getByLabel('Password', { exact: true }).fill(regulatorPassword)
      await reader.getByLabel('Revenue District Office (RDO)').selectOption('009')
      await reader.getByRole('button', { name: 'Sign In', exact: true }).click()
      await expect(reader.getByRole('heading', { name: 'No active grants for this RDO' })).toBeVisible()
      await expect(reader.getByLabel('Authorized company')).toHaveCount(0)
      await reader.getByLabel('Filter companies by RDO').selectOption('001')
      await expect(reader.getByLabel('Authorized company')).toHaveValue(/./)
      await expect(reader.getByLabel('Authorized RDO')).toHaveValue('001')
      await reader.getByRole('button', { name: 'Search records' }).click()
      await expect(reader.getByRole('region', { name: 'Regulator records' })).toContainText(name)
      await reader.getByLabel('Record category').selectOption('users')
      await reader.getByRole('button', { name: 'Search records' }).click()
      await expect(reader.getByRole('region', { name: 'Regulator records' })).toContainText('Synthetic Subscriber')
      await expect(reader.getByRole('region', { name: 'Regulator records' })).not.toContainText(email)
      await capture(reader, info.project.name + '-regulator-portal')
      await vendor.getByRole('button', { name: 'Revoke assignment' }).click()
      await expect(vendor.getByRole('status')).toHaveText('Assignment revoked.')
      await reader.reload()
      await expect(reader.getByRole('heading', { name: 'No active grants' })).toBeVisible()
    } finally {
      await Promise.all([vendorContext.close(), readerContext.close()])
    }
  })

  test('corporate registration, company and branch setup, company switching, and team invitation', async ({ page }, info) => {
    const servedErrors: string[] = []
    page.on('pageerror', error => servedErrors.push(error.message))
    page.on('response', response => { if (response.status() >= 500) servedErrors.push(response.url() + ': ' + response.status()) })
    const cdp = await page.context().newCDPSession(page)
    await cdp.send('Log.enable')
    cdp.on('Log.entryAdded', ({ entry }) => {
      if (entry.level === 'error' && !entry.text.includes('401')) servedErrors.push(entry.text)
    })
    const email = 'corporate-' + suffix() + '@example.test'
    const password = randomUUID()
    await register(page, email, password, 'b2b')
    await capture(page, info.project.name + '-pending-payment')

    execFileSync('dotnet', [fixtureApi(), '--provision-dev', email], {
      env: { ...process.env, ASPNETCORE_ENVIRONMENT: 'Development' },
      stdio: 'pipe',
    })
    await page.reload()
    await expect(page.getByText('Evaluation workspace · Production use not authorized', { exact: true })).toBeVisible()
    const administratorEmail = 'company-admin-' + suffix() + '@example.test'
    await createCompany(page, 'MNL', 'Synthetic Manila Company', info.project.name + '-onboarding', administratorEmail)
    await page.getByRole('link', { name: 'Open company setup' }).click()
    await expect(page.getByRole('heading', { name: 'Company setup', exact: true })).toBeVisible()
    await expect(page.getByRole('link', { name: 'Open SMTP and sender test' })).toBeVisible()
    await expect(page.getByRole('link', { name: 'Open Chart of accounts' })).toBeVisible()
    await expect(page.getByRole('link', { name: 'Open PTI and other BIR authorization evidence' })).toBeVisible()
    await expect(page.getByRole('link', { name: 'Open Accounting and e-commerce connections' })).toBeVisible()
    await page.getByRole('link', { name: 'Open Company details and logo' }).click()
    await page.getByLabel('Company logo (PNG)').setInputFiles({
      name: 'synthetic-logo.png', mimeType: 'image/png',
      buffer: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGNQTV8DAAHtATlNfC2AAAAAAElFTkSuQmCC', 'base64'),
    })
    await page.getByRole('button', { name: 'Save logo', exact: true }).click()
    await expect(page.getByRole('img', { name: 'Company logo preview' })).toBeVisible()
    await page.goto('/portal/client')
    await createCompany(page, 'CEB', 'Synthetic Cebu Company')
    await showWorkspaceNavigation(page)
    await page.getByLabel('Company File', { exact: true }).selectOption({ label: 'MNL · Synthetic Manila Company' })
    await expect(page.getByRole('heading', { name: 'Synthetic Manila Company' })).toBeVisible()
    await page.getByRole('link', { name: 'New transaction', exact: true }).click()
    await expect(page.getByText('Save · 0 credits', { exact: true })).toBeVisible()
    await workspaceLink(page, 'Email & Templates', 'Settings')
    await page.getByLabel('Sender name').fill('Synthetic Manila Sender')
    await page.getByLabel('Sender email').fill('sender@example.test')
    await page.getByRole('button', { name: 'Validate settings' }).click()
    await expect(page.getByRole('status')).toContainText('live connectivity are pending')
    await page.getByRole('button', { name: 'Save sender settings' }).click()
    await expect(page.getByRole('status')).toContainText('Sender settings saved')
    await page.getByRole('button', { name: 'Write local sender test' }).click()
    await expect(page.getByRole('status')).toContainText('Sender sample written')
    await expect(page.getByRole('table', { name: 'Local email test history' })).toContainText('Local preview written')

    await page.getByRole('button', { name: 'Email Templates', exact: true }).click()
    await page.getByLabel('Template name', { exact: true }).fill('Manila sales email')
    await page.getByLabel('Email subject').fill('Invoice {{DocumentNumber}}')
    await page.getByRole('button', { name: 'Preview email' }).click()
    await expect(page.getByText('Invoice SI-SAMPLE-001', { exact: true })).toBeVisible()
    await page.getByRole('button', { name: 'Save template', exact: true }).click()
    await expect(page.getByText('Saved version 1', { exact: true })).toBeVisible()
    await page.getByRole('button', { name: 'Write local test email' }).click()
    await expect(page.getByRole('status')).toContainText('No message was sent externally')

    await page.getByLabel('Document type').selectOption('credit-memo')
    await page.getByLabel('Template name', { exact: true }).fill('Manila credit memo email')
    await page.getByLabel('Email subject').fill('Credit Memo {{CreditMemoNumber}}')
    await page.getByRole('button', { name: 'Save template', exact: true }).click()
    await expect(page.getByText('Saved version 1', { exact: true })).toBeVisible()

    await page.getByRole('button', { name: 'PDF Templates', exact: true }).click()
    await page.getByLabel('Document type').selectOption('invoice')
    await expect(page.getByLabel('Template name', { exact: true })).toHaveCount(0)
    await expect(page.getByRole('button', { name: 'Save template', exact: true })).toHaveCount(0)
    await page.getByRole('button', { name: 'Preview PDF', exact: true }).click()
    await expect(page.getByRole('link', { name: 'Download sample PDF' })).toBeVisible()
    const brandedPreview = page.waitForEvent('download')
    await page.getByRole('link', { name: 'Download sample PDF' }).click()
    await (await brandedPreview).saveAs(info.outputPath('company-logo-invoice-preview.pdf'))
    await page.getByLabel('Document type').selectOption('credit-memo')
    await expect(page.getByRole('heading', { name: 'Credit Memo', exact: true })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Set as company default' })).toHaveCount(0)
    await capture(page, info.project.name + '-company-template')

    await showWorkspaceNavigation(page)
    await page.getByLabel('Company File', { exact: true }).selectOption({ label: 'CEB · Synthetic Cebu Company' })
    await expect(page.getByRole('heading', { name: 'Email Sender', exact: true })).toBeVisible()
    await expect(page.getByLabel('Sender name')).toHaveValue('')
    await showWorkspaceNavigation(page)
    await page.getByLabel('Company File', { exact: true }).selectOption({ label: 'MNL · Synthetic Manila Company' })
    await expect(page.getByLabel('Sender name')).toHaveValue('Synthetic Manila Sender')
    await expect(page.getByRole('table', { name: 'Local email test history' }).getByText('Local preview written')).toHaveCount(2)
    await workspaceLink(page, 'Subscriber Information', 'Settings')
    await page.getByLabel('Subscriber Name').fill('Updated Synthetic Subscriber')
    await page.getByRole('button', { name: 'Save subscriber information' }).click()
    await expect(page.getByRole('status')).toContainText('Saved.')
    await workspaceLink(page, 'Taxpayer Registration', 'Settings')
    await page.getByLabel('Registration Evidence PDF').setInputFiles({
      name: 'synthetic-registration.pdf', mimeType: 'application/pdf', buffer: Buffer.from('%PDF-1.4\n%%EOF'),
    })
    await page.getByRole('button', { name: 'Attach PDF evidence' }).click()
    await expect(page.getByText(/synthetic-registration\.pdf/)).toBeVisible()
    await workspaceLink(page, 'Branches', 'Settings')
    await page.getByLabel('Branch Code').fill('ANNEX')
    await page.getByLabel('Registered Branch Name').fill('Synthetic Annex')
    await page.getByLabel('Branch Address').fill('Synthetic annex address')
    await page.getByRole('button', { name: 'Create branch' }).click()
    await expect(page.getByRole('table').getByText('Synthetic Annex', { exact: true })).toBeVisible()
    await showWorkspaceNavigation(page)
    await page.getByLabel('Branch', { exact: true }).selectOption({ label: 'ANNEX · Synthetic Annex' })
    await workspaceLink(page, 'Overview')
    await expect(page.locator('dd').getByText('Synthetic Annex', { exact: true })).toBeVisible()
    await expect(page.locator('dd').getByText('Not verified', { exact: true })).toBeVisible()
    await expect(page.locator('dd').getByText('Disabled', { exact: true })).toBeVisible()
    await capture(page, info.project.name + '-workspace')

    const memberEmail = 'member-' + suffix() + '@example.test'
    await workspaceLink(page, 'Users & Access', 'Settings')
    await page.getByLabel('Invite Email').fill(memberEmail)
    await page.getByLabel('Assigned Role').selectOption('readonly')
    await page.getByRole('checkbox', { name: 'MNL · Synthetic Manila Company' }).check()
    await page.getByRole('button', { name: 'Send invitation' }).click()
    await expect(page.getByRole('table', { name: 'Team invitations' }).getByText(memberEmail)).toBeVisible()
    await page.getByRole('button', { name: 'Sign Out' }).click()
    await expect(page).toHaveURL(/\/sign-in$/)
    await page.goto(await emailLink(memberEmail, 'Your eFiscal invitation'))
    await page.getByLabel('Full name').fill('Synthetic Team Member')
    await page.getByLabel('Mobile number').fill('09000000000')
    const memberPassword = randomUUID()
    await page.getByLabel('New password', { exact: true }).fill(memberPassword)
    await page.getByLabel('Confirm new password').fill(memberPassword)
    await page.getByRole('checkbox', { name: /acknowledge the development terms/ }).check()
    await page.getByRole('checkbox', { name: /acknowledge the development privacy/ }).check()
    await page.getByRole('button', { name: 'Create account and accept' }).click()
    await expect(page.getByRole('heading', { name: 'Invitation accepted' })).toBeVisible()
    await signIn(page, memberEmail, memberPassword)
    await showWorkspaceNavigation(page)
    await expect(page.getByLabel('Company File', { exact: true }).locator('option')).toHaveText(['Select a company file', 'MNL · Synthetic Manila Company'])
    await expect(page.getByRole('link', { name: 'Add Company File' })).toHaveCount(0)
    await page.getByRole('button', { name: 'Sign Out' }).click()
    await expect(page).toHaveURL(/\/sign-in$/)
    await page.goto(await emailLink(administratorEmail, 'Your eFiscal invitation'))
    await page.getByLabel('Full name').fill('Synthetic Company Administrator')
    await page.getByLabel('Mobile number').fill('09000000000')
    const administratorPassword = randomUUID()
    await page.getByLabel('New password', { exact: true }).fill(administratorPassword)
    await page.getByLabel('Confirm new password').fill(administratorPassword)
    await page.getByRole('checkbox', { name: /acknowledge the development terms/ }).check()
    await page.getByRole('checkbox', { name: /acknowledge the development privacy/ }).check()
    await page.getByRole('button', { name: 'Create account and accept' }).click()
    await expect(page.getByRole('heading', { name: 'Invitation accepted' })).toBeVisible()
    await signIn(page, administratorEmail, administratorPassword)
    await page.getByRole('button', { name: 'Start company setup' }).click()
    await expect(page.getByRole('heading', { name: 'Company setup', exact: true })).toBeVisible()
    await expect(page.getByRole('link', { name: 'Open Company details and logo' })).toBeVisible()
    await workspaceLink(page, 'Users & Access', 'Settings')
    const companyTeam = page.getByRole('table', { name: 'Company access' })
    const staffRow = companyTeam.getByRole('row').filter({ hasText: 'Synthetic Team Member' })
    await staffRow.getByRole('button', { name: 'Suspend Synthetic Team Member' }).click()
    await page.getByRole('button', { name: 'Suspend company access', exact: true }).click()
    await expect(staffRow.getByRole('cell', { name: 'Suspended', exact: true })).toBeVisible()
    await staffRow.getByRole('button', { name: 'Restore Synthetic Team Member' }).click()
    await page.getByRole('button', { name: 'Restore company access', exact: true }).click()
    await expect(staffRow.getByRole('cell', { name: 'Active', exact: true })).toBeVisible()
    expect(servedErrors).toEqual([])
  })

  test('subscription checkout provisions the workspace and a duplicate top-up only adds credits once', async ({ page }, info) => {
    const email = 'paid-' + suffix() + '@example.test'
    const servedErrors: string[] = []
    const cdp = await page.context().newCDPSession(page)
    await cdp.send('Log.enable')
    cdp.on('Log.entryAdded', ({ entry }) => {
      if (entry.level === 'error' && !entry.text.includes('401')) servedErrors.push(entry.text)
    })
    page.on('pageerror', error => servedErrors.push(error.message))
    await register(page, email, randomUUID(), 'b2c')
    await page.getByRole('button', { name: 'Continue to checkout' }).click()
    await expect(page.getByText('Development payment simulator')).toBeVisible()
    await page.getByRole('button', { name: 'Simulate delayed confirmation' }).click()
    await expect(page.getByText('Processing', { exact: true })).toBeVisible()
    await capture(page, info.project.name + '-billing-checkout')
    await page.getByRole('button', { name: 'Confirm delayed payment' }).click()
    await expect(page.getByText(/subscriber account is ready/)).toBeVisible()
    await page.getByRole('link', { name: 'Open client workspace' }).click()
    await showWorkspaceNavigation(page)
    await expect(page.getByRole('link', { name: 'Add Company File' })).toHaveCount(0)
    await expect(page.getByRole('heading', { name: 'Waiting for company setup' })).toBeVisible()
    await workspaceLink(page, 'Subscription', 'Credits & Billing')
    await expect(page.getByRole('heading', { name: 'Business subscription' })).toBeVisible()
    await page.getByRole('button', { name: 'Add demo payment method' }).click()
    await page.getByRole('button', { name: 'Authorize automatic renewal' }).click()
    await expect(page.getByText('Consent recorded', { exact: true })).toBeVisible()
    await capture(page, info.project.name + '-subscription')
    await page.getByRole('link', { name: 'Buy Credits', exact: true }).click()
    await page.getByLabel('Credit package', { exact: true }).selectOption({ label: '100 Save & Send Credits' })
    await page.getByRole('button', { name: 'Proceed to checkout' }).click()
    await page.getByRole('button', { name: 'Simulate duplicate confirmation' }).click()
    await expect(page.getByText(/Purchased credits are available/)).toBeVisible()
    await page.getByRole('link', { name: 'Return to workspace' }).click()
    await expect(page.getByText('12,100', { exact: true })).toBeVisible()
    await expect(page.getByText('Purchased top-up', { exact: true })).toBeVisible()
    await capture(page, info.project.name + '-credit-wallet')
    const download = page.waitForEvent('download')
    await page.getByRole('link', { name: /Export credit history/ }).click()
    expect((await download).suggestedFilename()).toBe('save-and-send-credit-history.csv')
    await workspaceLink(page, 'Billing History', 'Credits & Billing')
    await page.getByLabel('Payment purpose').selectOption('CreditTopUp')
    await page.getByRole('button', { name: /^mock-/ }).click()
    await expect(page.getByRole('heading', { name: 'Development payment record' })).toBeVisible()
    await capture(page, info.project.name + '-billing-history')
    expect(servedErrors).toEqual([])
  })

  test('website Free Demo activates a one-year account with 5,000 credits', async ({ page }, info) => {
    const catalog = await (await page.request.get('/api/billing/catalog')).json()
    test.skip(!catalog.testOffers?.length, 'Enable local subscription test offers.')
    const email = 'demo-' + suffix() + '@example.test'
    const password = randomUUID()
    await page.goto('/pricing')
    await expect(page.getByRole('heading', { name: '₱1 Payment Test', exact: true })).toBeVisible()
    await page.getByRole('link', { name: 'Start Free Practice Account', exact: true }).click()
    await expect(page).toHaveURL(/plan=free-demo&billing=annual/)
    await page.getByLabel('Subscriber classification').selectOption('b2c')
    await page.getByLabel('Full name').fill('Synthetic Demo Owner')
    await page.getByLabel('Email address').fill(email)
    await page.getByLabel('Mobile number').fill('09000000000')
    await page.getByLabel('Password', { exact: true }).fill(password)
    await page.getByLabel('Confirm password', { exact: true }).fill(password)
    await page.getByRole('checkbox', { name: /acknowledge the development terms/ }).check()
    await page.getByRole('checkbox', { name: /acknowledge the development privacy/ }).check()
    await page.getByRole('button', { name: 'Create Account' }).click()
    await expect(page.getByRole('heading', { name: 'Check your email' })).toBeVisible()
    await page.goto(await emailLink(email, 'Verify your email'))
    await page.getByRole('button', { name: 'Verify email' }).click()
    await expect(page.getByRole('heading', { name: 'Email verified' })).toBeVisible()
    await signIn(page, email, password)
    await page.getByRole('button', { name: 'Activate Practice Account' }).click()
    await expect(page.getByRole('heading', { name: 'Waiting for company setup' })).toBeVisible()
    const { subscribers } = await (await page.request.get('/api/workspace')).json()
    expect(subscribers).toHaveLength(1)
    const summary = await (await page.request.get('/api/billing/subscribers/' + subscribers[0].id + '/summary')).json()
    expect(summary.wallet.available).toBe(5000)
    expect(summary.billingFrequency).toBe('annual')
    expect(summary.renewalAvailable).toBe(false)
    await capture(page, info.project.name + '-free-demo')
  })


  for (const status of ['VAT', 'NonVAT'] as const) test('previews an invoice with CWT, signature and PTI for ' + status, async ({ page, browser }, info) => {
    test.setTimeout(120_000)
    const name = 'Synthetic ' + status + ' Permit ' + suffix()
    await register(page, 'permit-' + suffix() + '@example.test', randomUUID(), 'b2b')
    await page.getByRole('button', { name: 'Continue to checkout' }).click()
    await page.getByRole('button', { name: 'Simulate successful payment' }).click()
    await page.getByRole('link', { name: 'Open client workspace' }).click()
    await createCompany(page, 'FISCAL', name)
    const { active } = await (await page.request.get('/api/workspace')).json()
    const base = '/api/workspace/' + active.subscriberId + '/companies/' + active.companyId
    const token = (await (await page.request.get('/api/auth/csrf')).json()).token
    const date = new Intl.DateTimeFormat('sv-SE', { timeZone: 'Asia/Manila' }).format(new Date())
    async function mutate(path: string, data: object, method = 'POST') {
      const response = await page.request.fetch(base + path, { data, method, headers: { 'X-EFiscal-CSRF': token } })
      expect(response.ok(), await response.text()).toBeTruthy()
      return response.status() === 204 ? null : response.json()
    }
    if (status === 'NonVAT') await mutate('/taxpayer', { tin: '000000000', vatStatus: status, rdoCode: '001', effectiveFrom: date }, 'PUT')
    const unit = (await mutate('/master-data/units', { code: 'EA', name: 'Each', active: true, data: { symbol: 'ea' } })).id
    const tax = (await mutate('/master-data/tax-groups', { code: 'SALE', name: status, active: true, data: {
      classification: status === 'VAT' ? 'VATable' : status, treatment: 'Exclusive', rounding: 'HalfAway', effectiveFrom: date, companyAuthorized: true,
      authority: status === 'VAT' ? 'PH-NIRC-STANDARD-VAT' : 'PH-NONVAT-SELLER',
      components: status === 'VAT' ? [{ kind: 'VAT', basis: 'NetSales', rate: '12' }] : [],
    } })).id
    const item = (await mutate('/master-data/items', { code: 'MED', name: 'Synthetic medicine', active: true,
      data: { itemType: 'Goods', price: '100', unit, taxGroup: tax } })).id
    const customer = (await mutate('/master-data/customers', { code: 'ELIGIBLE', name: 'Synthetic eligible buyer', active: true,
      data: { classification: 'Individual', email: 'eligible@example.test' } })).id
    const category = status === 'VAT' ? 'SeniorCitizen' : 'PWD'
    const discount = (await mutate('/master-data/discount-groups', { code: 'STAT', name: category, active: true, data: {
      category, method: 'Percentage', amount: '20', scope: 'Line', priority: '10', combination: 'Exclusive', taxTreatment: 'VATExempt',
      authority: status === 'VAT' ? 'PH-SC-MEDICINE' : 'PH-PWD-MEDICINE', companyAuthorized: true, item, effectiveFrom: date,
    } })).id
    const vendorContext = await browser.newContext({ baseURL: new URL(page.url()).origin, viewport: page.viewportSize()! })
    try {
      const vendor = await vendorContext.newPage()
      await vendor.goto('/admin/sign-in')
      await vendor.getByLabel('Administrator email').fill(process.env.EFISCAL_PHASE7_VENDOR_EMAIL!)
      await vendor.getByLabel('Password', { exact: true }).fill(process.env.EFISCAL_PHASE7_VENDOR_PASSWORD!)
      await vendor.getByRole('button', { name: 'Sign In', exact: true }).click()
      await vendor.getByRole('link', { name: 'Companies', exact: true }).click()
      await vendor.getByLabel('Search Companies').fill(name)
      await vendor.getByRole('button', { name: 'Search', exact: true }).click()
      await vendor.getByRole('row').filter({ hasText: name }).getByRole('link', { name: 'Invoice permit' }).click()
      await vendor.getByLabel('Permit to Issue (PTI) number').fill('QA-PTI-0001')
      await vendor.getByLabel('PTI issue date').fill(date)
      await vendor.getByLabel('Valid from', { exact: true }).fill(date)
      await vendor.getByLabel('Valid through').fill('2099-12-31')
      await vendor.getByLabel('First approved serial').fill('20')
      await vendor.getByLabel('Last approved serial').fill('21')
      await vendor.getByRole('checkbox', { name: 'Set up automatic Sales Invoice numbering from this approved range' }).check()
      await vendor.getByRole('button', { name: 'Publish invoice permit' }).click()
      await expect(vendor.getByRole('status')).toContainText('Invoice permit and automatic numbering published.')
      await expect(vendor.getByText('SI-000020', { exact: true })).toBeVisible()
    } finally { await vendorContext.close() }

    await page.goto('/portal/client/documents/SalesInvoice/new')
    await chooseSearchOption(page, 'Customer', customer)
    await chooseSearchOption(page, 'Item for line 1', item)
    await page.getByLabel('Quantity for line 1', { exact: true }).fill('2')
    await chooseSearchOption(page, 'Discount preset for line 1', discount)
    await page.getByText('Eligibility evidence', { exact: true }).click()
    await page.getByLabel('Eligibility scenario').selectOption(category)
    await page.getByLabel('Eligible quantity').fill('1')
    for (const flag of ['Checked customer eligibility and identity', 'Confirmed personal and exclusive use', 'Confirmed the item is covered', 'Checked supporting evidence'])
      await page.getByRole('checkbox', { name: flag }).check()
    await page.getByRole('tab', { name: 'Tax & discounts' }).click()
    if (!(await page.getByLabel('Statutory discount category').isVisible()))
      await page.getByText('Statutory discount ID and signature', { exact: true }).click()
    await page.getByLabel('Statutory discount category').selectOption(category)
    await page.getByLabel('Statutory or government-issued ID number').fill('QA-BUYER-ID')
    const signature = page.getByLabel('Buyer signature')
    await signature.evaluate(canvas => canvas.scrollIntoView({ block: 'center' }))
    await expect.poll(() => signature.evaluate(canvas => {
      const rect = canvas.getBoundingClientRect()
      return document.elementFromPoint(rect.left + rect.width * .2, rect.top + rect.height * .4) === canvas
    })).toBe(true)
    const box = (await signature.boundingBox())!
    const points = [[.2, .4], [.42, .7], [.78, .3]].map(([x, y]) => ({ x: box.x + box.width * x, y: box.y + box.height * y }))
    if (info.project.name === 'mobile') {
      const input = await page.context().newCDPSession(page)
      await input.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [points[0]] })
      for (const point of points.slice(1))
        await input.send('Input.dispatchTouchEvent', { type: 'touchMove', touchPoints: [point] })
      await input.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] })
      await input.detach()
    } else {
      await page.mouse.move(points[0].x, points[0].y)
      await page.mouse.down()
      for (const point of points.slice(1)) await page.mouse.move(point.x, point.y, { steps: 4 })
      await page.mouse.up()
    }
    await expect(page.getByText('Signature captured')).toBeVisible()
    await page.getByText('Expanded withholding tax (EWT)', { exact: true }).click()
    await chooseSearchOption(page, 'Expanded withholding tax', 'buyer-confirmed')
    await page.getByLabel('Alphanumeric Tax Code (ATC)').fill('QA123')
    await page.getByLabel('Income-payment classification').fill('Synthetic buyer-confirmed payment')
    await page.getByLabel('CWT rate (%)').fill('2')
    await page.getByLabel('CWT tax base (PHP)').fill('180')
    await page.getByLabel('Buyer withholding reference').fill('QA-CWT')
    await page.getByRole('checkbox', { name: /The buyer confirmed/ }).check()
    const payment = status === 'VAT' ? 'Cash sales' : 'Charge sales'
    const otherPayment = status === 'VAT' ? 'Charge sales' : 'Cash sales'
    await page.getByRole('tab', { name: 'Terms & references' }).click()
    await page.getByRole('radio', { name: otherPayment, exact: true }).check()
    await page.getByRole('radio', { name: payment, exact: true }).check()
    await expect(page.getByRole('radio', { name: otherPayment, exact: true })).not.toBeChecked()
    await expect(page.getByText('Payment method · ' + payment, { exact: true })).toBeVisible()
    await expect(page.getByLabel('Financial totals')).toContainText(status === 'VAT' ? '188.4' : '176.4')
    const file = page.waitForResponse(response => response.url().endsWith('/pdf-preview') && response.ok())
    await page.getByRole('button', { name: 'Preview PDF' }).click()
    const { getDocument } = await import('pdfjs-dist/legacy/build/pdf.mjs')
    const bytes = await (await file).body()
    const preview = getDocument({ data: new Uint8Array(bytes), verbosity: 0 })
    try {
      const pdf = await preview.promise
      const pages = await Promise.all(Array.from({ length: pdf.numPages }, (_, i) =>
        pdf.getPage(i + 1).then(sheet => sheet.getTextContent())))
      const content = pages.flatMap(sheet => sheet.items.map(entry => 'str' in entry ? entry.str : '')).join(' ').replace(/\s+/g, ' ')
      for (const label of ['Less: Withholding Tax', 'QA-BUYER-ID', 'QA-PTI-0001', 'SI-000020 to SI-000021',
        '[X] ' + payment.toUpperCase(), '[ ] ' + otherPayment.toUpperCase()])
        expect(content).toContain(label)
      if (status === 'VAT') expect(content).toContain('VATable Sales')
      else {
        expect(content).toContain('THIS DOCUMENT IS NOT VALID FOR CLAIM OF INPUT TAX')
        expect(content).toContain('Non-VAT Sales')
        expect(content).not.toContain('Total VAT-Exempt Sales')
      }
    } finally { await preview.destroy() }
    await expect(page.getByRole('img', { name: 'Document PDF preview page 1' })).toBeVisible()
    await capture(page, info.project.name + '-' + status.toLowerCase() + '-permit-invoice')
    if (process.env.EFISCAL_SCREENSHOTS)
      await writeFile(join(process.env.EFISCAL_SCREENSHOTS, info.project.name + '-' + status.toLowerCase() + '-permit-invoice.pdf'), bytes)
  })

  test('Sales Order grid shows discount rates, VAT choices, withholding and live errors', async ({ page }, info) => {
    const name = 'Synthetic Order Entry ' + suffix()
    await register(page, 'order-grid-' + suffix() + '@example.test', randomUUID(), 'b2b')
    await page.getByRole('button', { name: 'Continue to checkout' }).click()
    await page.getByRole('button', { name: 'Simulate successful payment' }).click()
    await page.getByRole('link', { name: 'Open client workspace' }).click()
    await createCompany(page, 'GRID', name)
    const { active } = await (await page.request.get('/api/workspace')).json()
    const company = '/api/workspace/' + active.subscriberId + '/companies/' + active.companyId
    const token = (await (await page.request.get('/api/auth/csrf')).json()).token
    async function mutate(path: string, data: object, method = 'POST') {
      const response = await page.request.fetch(company + path, { method, data, headers: { 'X-EFiscal-CSRF': token } })
      expect(response.ok(), await response.text()).toBeTruthy()
      return response.json()
    }
    const master = async (kind: string, code: string, data: object) => (await mutate('/master-data/' + kind,
      { code, name: code, active: true, data })).id as string
    const unit = await master('units', 'EA', { symbol: 'ea' })
    const item = await master('items', 'GRID-ITEM', { itemType: 'Goods', unit, price: '112' })
    const customer = await master('customers', 'GRID-BUYER', { classification: 'Corporate', email: 'grid-buyer@example.test' })
    await master('discount-groups', 'GRID-DISCOUNT', { category: 'Commercial', method: 'Percentage', amount: '5',
      scope: 'Line', taxTreatment: 'ReduceBase', effectiveFrom: '2026-01-01' })
    await page.goto('/portal/client/master-data/discount-groups')
    await page.getByRole('button', { name: 'Add Discount Group', exact: true }).click()
    const dialog = page.getByRole('dialog')
    await expect(dialog).toBeVisible()
    await expect(dialog.getByLabel('Calculation priority')).toHaveCount(0)
    await expect(dialog.getByLabel('Combination rule')).toHaveCount(0)
    await page.keyboard.press('Escape')

    await page.goto('/portal/client/documents/SalesOrder/new')
    await chooseSearchOption(page, 'Customer', customer)
    await chooseSearchOption(page, 'Item for line 1', item)
    const price = page.getByLabel('Unit price override for line 1', { exact: true })
    await expect(price).toHaveAttribute('placeholder', '112.00')
    await expect(price).toBeEditable()
    const preset = 'Discount preset for line 1'
    const rate = page.getByLabel('Discount rate for line 1', { exact: true })
    await page.getByRole('button', { name: preset }).click()
    const presets = page.getByRole('listbox', { name: preset + ' results' })
    for (const label of ['Regular Discount', 'No Discount', 'SC', 'PWD', 'NAAC', 'MOV', 'SP'])
      await expect(presets.getByRole('option', { name: label, exact: true })).toBeVisible()
    await presets.getByRole('option', { name: 'SC', exact: true }).click()
    await expect(rate).toHaveText('20%')
    await expect(page.getByLabel('Line item errors')).toContainText('Enter the discount ID number')
    await chooseSearchOption(page, preset, { label: 'Regular Discount' })
    await rate.fill('101')
    const pricing = page.getByLabel('VAT pricing for line 1')
    const code = page.getByLabel('VAT code for line 1')
    const errors = page.getByLabel('Line item errors')
    await expect(errors).toContainText('Enter a discount from 0% to 100%.')
    await expect(code.locator('option')).toHaveText(['Select VAT code', '12%', 'ZRT', 'EXT', 'NVT'])
    await code.selectOption('ZRT')
    await expect(pricing).toHaveValue('Exclusive')
    await expect(pricing).toBeDisabled()
    await code.selectOption('VAT')
    await expect(pricing).toBeEnabled()
    await pricing.selectOption('Inclusive')
    await expect(code).toHaveValue('VAT')
    await expect(code).toBeEnabled()
    await rate.fill('10')
    await expect(page.getByLabel('Amount for line 1')).toHaveText('100.80')
    await page.getByLabel('Discount type for line 1').selectOption('Fixed')
    await rate.fill('11.2')
    await page.getByLabel('WHT for line 1').selectOption('2')
    await page.getByRole('checkbox', { name: /Government transaction.*CWHT/ }).check()
    await expect(page.getByLabel('CWHT amount for line 1')).toHaveText('4.50')
    await expect(page.getByLabel('Financial totals')).toContainText('94.5')
    await expect(errors).toHaveCount(0)
    await capture(page, info.project.name + '-sales-order-line-items')

    await mutate('/configuration/sender', { expectedRevision: 0, profile: { senderName: 'Grid QA', senderEmail: 'grid@example.test',
      provider: 'platform', cc: [], bcc: [] } }, 'PUT')
    const options = await (await page.request.get(company + '/documents/SalesInvoice/options')).json()
    const date = await page.getByLabel('Document date', { exact: true }).inputValue()
    async function commit(type: string, document: object) {
      const path = '/documents/' + type
      const { confirmation } = await mutate(path + '/preview', document)
      return mutate(path + '/commit', { key: randomUUID(), confirmation, document })
    }
    const transaction = { action: 'CommitAndSend', date, branchId: options.branches[0].id, customerId: customer }
    const invoice = await commit('SalesInvoice', { ...transaction,
      lines: [{ itemId: item, quantity: '1', unitPrice: '34995.00', vatPricing: 'Exclusive', vatCode: 'VAT', whtRate: 1,
        manualDiscount: { method: 'Percentage', value: '20' } }] })
    const source = await (await page.request.get(company + '/documents/SalesInvoice/' + invoice.id + '/source-lines')).json()
    const memo = await commit('CreditMemo', { ...transaction, sourceDocumentId: invoice.id, adjustmentKind: 'Return', adjustmentReason: 'Synthetic return',
      lines: [{ itemId: item, quantity: '1', sourceLineId: source.lines[0].id }] })
    await page.goto('/portal/client/documents/SalesInvoice/' + invoice.id)
    await expect(page.getByText('Fully credited', { exact: true })).toBeVisible()
    await expect(page.getByRole('link', { name: 'Create linked Credit Memo', exact: true })).toHaveCount(0)
    await expect(page.getByRole('region', { name: 'Related documents' }).getByRole('link', { name: memo.number })).toBeVisible()
    const { getDocument } = await import('pdfjs-dist/legacy/build/pdf.mjs')
    for (const [type, id, grossLabel] of [['SalesInvoice', invoice.id, 'Total Sales (VAT Inclusive)'],
      ['CreditMemo', memo.id, 'Gross sales (VAT inclusive)']]) {
      const url = company + '/documents/' + type + '/' + id + '/pdf'
      await expect.poll(async () => (await page.request.get(url)).status()).toBe(200)
      const bytes = await (await page.request.get(url)).body()
      const task = getDocument({ data: new Uint8Array(bytes), verbosity: 0 })
      try {
        const pdf = await task.promise
        const pages = await Promise.all(Array.from({ length: pdf.numPages }, (_, i) =>
          pdf.getPage(i + 1).then(sheet => sheet.getTextContent())))
        const content = pages.flatMap(sheet => sheet.items.map(entry => 'str' in entry ? entry.str : '')).join(' ').replace(/\s+/g, ' ')
        expect(content).toContain(grossLabel)
        for (const amount of ['38,354.52', '6,999.00', '3,359.52', '279.96', '31,075.56']) expect(content).toContain(amount)
      } finally { await task.destroy() }
    }

    page.once('dialog', prompt => void prompt.accept())
    await page.goto('/portal/client/reports')
    await page.getByRole('button', { name: 'Run report' }).click()
    const sales = page.getByRole('region', { name: 'Sales Register results' })
    await expect(sales.getByRole('columnheader')).toHaveText(['Document date', 'Number', 'Customer', 'Branch', 'Currency',
      'Gross Sales VAT Inclusive', 'Discounts', 'VAT', 'Net Sales Amount'])
    await expect(sales.getByRole('row').filter({ hasText: invoice.number }).getByRole('cell', { name: '38,354.52', exact: true })).toBeVisible()
    await page.getByLabel('Report', { exact: true }).selectOption('activity-register')
    await page.getByRole('button', { name: 'Run report' }).click()
    await expect(page.getByRole('region', { name: 'Sales and Credit Memo Detail results' }).getByRole('row').filter({ hasText: memo.number }))
      .toContainText('(31,355.52)')
  })

  test('invited company administrator commits a Sales Order, issues an invoice and credits a return', async ({ page: owner, browser }, info) => {
    test.setTimeout(150_000)
    const email = 'documents-' + suffix() + '@example.test'
    await register(owner, email, randomUUID(), 'b2b')
    await owner.getByRole('button', { name: 'Continue to checkout' }).click()
    await owner.getByRole('button', { name: 'Simulate successful payment' }).click()
    await owner.getByRole('link', { name: 'Open client workspace' }).click()
    const administratorEmail = 'invoice-admin-' + suffix() + '@example.test'
    await createCompany(owner, 'DOCS', 'Synthetic Invoice Company', undefined, administratorEmail)
    const page = await browser.newPage({ baseURL: new URL(owner.url()).origin, viewport: owner.viewportSize()! })
    const faults: string[] = []
    const cdp = await page.context().newCDPSession(page)
    await cdp.send('Log.enable')
    cdp.on('Log.entryAdded', ({ entry }) => {
      if (entry.level === 'error' && !entry.text.includes('401')) faults.push(entry.text)
    })
    page.on('pageerror', error => faults.push(error.message))
    page.on('response', response => { if (response.status() >= 500) faults.push(response.url() + ': ' + response.status()) })
    const navigation = owner.getByRole('navigation', { name: 'Client workspace', exact: true })
    await navigation.getByRole('button', { name: 'Integrations', exact: true }).click()
    await expect(navigation.getByRole('link', { name: 'My Connections', exact: true })).toBeVisible()
    await expect(navigation.getByRole('link', { name: 'External Company Files', exact: true })).toHaveCount(0)
    await expect(navigation.getByRole('link', { name: 'Connected Stores', exact: true })).toHaveCount(0)
    await expect(navigation.getByRole('link', { name: 'Field Mapping', exact: true })).toHaveCount(0)
    await navigation.locator('summary:visible').filter({ hasText: 'More tools' }).click()
    await expect(navigation.getByRole('link', { name: 'Field Mapping', exact: true })).toBeVisible()
    await navigation.getByRole('link', { name: 'Integration Marketplace', exact: true }).click()
    await owner.getByLabel('Search integrations').fill('AccountingSuite')
    await owner.getByRole('link', { name: 'Connection guide for AccountingSuite / 1C' }).click()
    await expect(owner.getByRole('button', { name: 'Request integration for AccountingSuite / 1C' })).toBeVisible()
    await expect(owner.getByRole('heading', { name: 'How to connect AccountingSuite / 1C' })).toBeVisible()
    await approveMarketplaceIntegration(owner, 'accountingsuite')
    await owner.reload()
    await expect(owner.getByText('1 per subscriber account', { exact: true })).toBeVisible()
    await expect(owner.getByText('Available for testing', { exact: true })).toBeVisible()
    await expect(owner.getByRole('link', { name: 'Review subscription' })).toHaveAttribute('href', '/portal/client/subscription')
    await expect(owner.getByRole('heading', { name: 'AccountingSuite test connection' })).toBeVisible()
    await expect(owner.getByLabel('Windows bridge public key fingerprint')).toBeVisible()
    await page.goto(await emailLink(administratorEmail, 'Your eFiscal invitation'))
    await page.getByLabel('Full name').fill('Synthetic Invoice Administrator')
    await page.getByLabel('Mobile number').fill('09000000000')
    const administratorPassword = randomUUID()
    await page.getByLabel('New password', { exact: true }).fill(administratorPassword)
    await page.getByLabel('Confirm new password').fill(administratorPassword)
    await page.getByRole('checkbox', { name: /acknowledge the development terms/ }).check()
    await page.getByRole('checkbox', { name: /acknowledge the development privacy/ }).check()
    await page.getByRole('button', { name: 'Create account and accept' }).click()
    await expect(page.getByRole('heading', { name: 'Invitation accepted' })).toBeVisible()
    await signIn(page, administratorEmail, administratorPassword)
    await page.getByRole('button', { name: 'Start company setup' }).click()
    await expect(page.getByRole('heading', { name: 'Company setup', exact: true })).toBeVisible()
    await page.getByRole('link', { name: 'Add Sales Invoice', exact: true }).click()
    await expect(page.getByRole('heading', { name: 'New Sales Invoice' })).toBeVisible()
    await expect(page.getByRole('tab', { name: 'Items' })).toHaveAttribute('aria-selected', 'true')
    await expect(page.getByRole('link', { name: 'Manage items' })).toHaveAttribute('target', '_blank')
    await page.getByRole('tab', { name: 'Terms & references' }).click()
    await expect(page.getByRole('link', { name: 'Manage customers' })).toHaveAttribute('target', '_blank')
    const workspace = await (await page.request.get('/api/workspace')).json()
    const { subscriberId, companyId } = workspace.active
    const company = '/api/workspace/' + subscriberId + '/companies/' + companyId
    const token = (await (await page.request.get('/api/auth/csrf')).json()).token
    async function mutate(path: string, data: object, method = 'POST') {
      const response = await page.request.fetch(path, { data, method, headers: { 'X-EFiscal-CSRF': token } })
      expect(response.ok(), await response.text()).toBeTruthy()
      return response.json()
    }
    const master = company + '/master-data/'
    const discount = (await mutate(master + 'discount-groups', { code: 'LINE5', name: 'Five percent', active: true, data: {
      category: 'Commercial', method: 'Percentage', amount: '5', scope: 'Line', priority: '10',
      combination: 'Stackable', taxTreatment: 'ReduceBase', effectiveFrom: '2026-01-01',
    } })).id
    const unit = (await mutate(master + 'units', { code: 'EA', name: 'Each', active: true, data: { symbol: 'ea' } })).id
    const taxGroup = (await mutate(master + 'tax-groups', { code: 'VAT', name: 'Domestic VAT', active: true, data: {
      classification: 'VATable', treatment: 'Exclusive', rounding: 'HalfAway', effectiveFrom: '2026-01-01', companyAuthorized: true,
      authority: 'PH-NIRC-STANDARD-VAT', components: [{ kind: 'VAT', basis: 'NetSales', rate: '12' }],
    } })).id
    const item = (await mutate(master + 'items', { code: 'SERVICE', name: 'Consultation', active: true,
      data: { itemType: 'Services', unit, price: '100', taxGroup, description: 'Synthetic consulting service' } })).id
    const customer = (await mutate(master + 'customers', { code: 'BUYER', name: 'Buyer Company', active: true,
      data: { classification: 'Corporate', registeredName: 'Buyer Company', email: 'synthetic-buyer@example.test' } })).id
    const root = '/portal/client/documents'
    await page.goto(root + '/numbering?type=SalesInvoice&date=2026-01-01')
    await expect(page.getByLabel('Document type', { exact: true })).toHaveValue('SalesInvoice')
    for (const [type, prefix] of [['SalesInvoice', 'SI-'], ['CreditMemo', 'CM-']]) {
      await page.getByLabel('Document type', { exact: true }).selectOption(type)
      await expect(page.getByRole('button', { name: 'Publish numbering revision' })).toHaveCount(0)
      await expect(page.getByRole('region', { name: 'Series revisions' })).toContainText(prefix + '000001')
    }
    async function balance() {
      return (await (await owner.request.get('/api/billing/subscribers/' + subscriberId + '/summary')).json()).wallet.available
    }
    const starting = await balance()
    await workspaceLink(page, 'Email & Templates', 'Settings')
    await page.getByRole('button', { name: 'PDF Templates', exact: true }).click()
    await page.getByLabel('Document type').selectOption('invoice')
    await expect(page.getByLabel('Preview format')).toHaveValue('B1')
    await page.getByRole('button', { name: 'Preview PDF', exact: true }).click()
    await expect(page.getByTitle('VAT Invoice PDF preview')).toBeVisible()
    const sampleDownload = page.waitForEvent('download')
    await page.getByRole('link', { name: 'Download sample PDF' }).click()
    const samplePdf = await sampleDownload
    expect(samplePdf.suggestedFilename()).toBe('invoice-b1-preview.pdf')
    await samplePdf.saveAs(info.outputPath('invoice-b1-preview.pdf'))

    await page.getByRole('link', { name: 'New transaction', exact: true }).click()
    await page.getByRole('link', { name: 'Sales Order', exact: true }).click()
    await page.getByRole('link', { name: 'Add Sales Order', exact: true }).click()
    await expect(page.getByRole('heading', { name: 'New Sales Order', exact: true })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Save', exact: true })).toBeDisabled()
    await page.getByRole('button', { name: 'Customer', exact: true }).click()
    await page.getByRole('combobox', { name: 'Find customer', exact: true }).fill('BUYER')
    await page.getByRole('listbox', { name: 'Customer results' }).getByRole('option', { name: 'BUYER · Buyer Company', exact: true }).click()
    await expect(page.getByLabel('Customer', { exact: true })).toHaveAttribute('data-selected-value', customer)
    await expect(page.getByRole('button', { name: 'Currency', exact: true })).toHaveText('PHP · Default')
    await page.getByRole('button', { name: 'Item for line 1', exact: true }).click()
    await page.getByRole('combobox', { name: 'Find item for line 1', exact: true }).fill('SERVICE')
    await page.getByRole('listbox', { name: 'Item for line 1 results' }).getByRole('option', { name: 'SERVICE · Consultation', exact: true }).click()
    await expect(page.getByLabel('Item for line 1', { exact: true })).toHaveAttribute('data-selected-value', item)
    await page.getByLabel('Quantity for line 1', { exact: true }).fill('3')
    await expect(page.getByLabel('Amount for line 1')).toHaveText('336.00')
    await page.getByLabel('VAT pricing for line 1').selectOption('Inclusive')
    await expect(page.getByLabel('Amount for line 1')).toHaveText('300.00')
    await page.getByLabel('VAT pricing for line 1').selectOption('Exclusive')
    await chooseSearchOption(page, 'Discount preset for line 1', discount)
    await page.getByRole('tab', { name: 'Terms & references' }).click()
    await page.getByRole('checkbox', { name: 'Allow partial invoicing' }).check()
    await expect(page.getByRole('heading', { name: 'Calculated document totals' })).toBeVisible()
    await expect(page.getByLabel('Financial totals')).toContainText('319.2')
    await expect(page.getByRole('button', { name: 'Save & Send', exact: true })).toHaveCount(0)
    await expect(page.getByRole('button', { name: 'Save', exact: true })).toBeEnabled()
    await page.getByRole('button', { name: 'Save', exact: true }).click()
    await expect(page.getByRole('heading', { name: 'SO-000001', exact: true })).toBeVisible()
    await expect(page.getByText('Committed · Read-only')).toBeVisible()
    expect(await balance()).toBe(starting)
    await expect(page.getByRole('link', { name: 'Create invoice from order' })).toBeVisible()
    await page.goto('/portal/client/documents/SalesInvoice/new')
    await chooseSearchOption(page, 'Customer', customer)
    await chooseSearchOption(page, 'Committed Sales Order', { label: 'SO-000001 · ' + await page.getByLabel('Document date', { exact: true }).inputValue() })
    await expect(page.getByLabel('Currency', { exact: true })).toHaveValue('PHP')
    await page.getByRole('tab', { name: 'Tax & discounts' }).click()
    const fiscalSetup = page.getByRole('navigation', { name: 'Fiscal setup' })
    await expect(fiscalSetup.getByRole('link', { name: 'Withholding tax' })).toHaveAttribute('target', '_blank')
    await expect(fiscalSetup.getByRole('link', { name: 'VAT codes' })).toBeVisible()
    await expect(fiscalSetup.getByRole('link', { name: 'Discount groups' })).toBeVisible()
    await page.getByRole('tab', { name: 'Terms & references' }).click()
    await expect(page.getByRole('link', { name: 'Document numbering' })).toHaveAttribute('href', /numbering\?type=SalesInvoice&branch=/)
    await page.getByRole('tab', { name: 'Items' }).click()
    await page.getByRole('button', { name: 'Add SERVICE from source' }).click()
    await page.getByLabel('Quantity for line 1', { exact: true }).fill('2')
    await expect(page.getByLabel('Discount preset for line 1', { exact: true })).toHaveAttribute('data-selected-value', discount)
    await expect(page.getByLabel('VAT code for line 1', { exact: true })).toHaveValue('VAT')
    await expect(page.getByLabel('Unit price override for line 1', { exact: true })).toHaveValue('100.00')
    await expect(page.getByLabel('Financial totals')).toContainText('212.8')
    await expect(page.getByText('Recipient · synthetic-buyer@example.test', { exact: true })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Save & Send', exact: true })).toBeDisabled()
    const senderPopup = page.waitForEvent('popup')
    await page.getByRole('link', { name: 'Open sender settings in a new tab' }).click()
    const sender = await senderPopup
    await sender.getByLabel('Sender name').fill('Demo Seller')
    await sender.getByLabel('Sender email').fill('seller@example.test')
    await sender.getByRole('button', { name: 'Save sender settings' }).click()
    await expect(sender.getByRole('status')).toContainText('Sender settings saved')
    await sender.close()
    await page.getByRole('button', { name: 'Refresh review' }).click()
    await expect(page.getByRole('button', { name: 'Save & Send', exact: true })).toBeEnabled()
    await expect(page.getByLabel('Quantity for line 1', { exact: true })).toHaveValue('2.00')
    await page.getByRole('tab', { name: 'Delivery' }).click()
    await page.getByRole('button', { name: 'Personalize email message' }).click()
    const emailBody = page.getByLabel('Email message for this transaction')
    await expect(emailBody).toHaveValue(/Dear \{\{CustomerName\}\}/)
    await emailBody.fill('Thank you. The total is {{DocumentTotal}}.')
    await page.getByRole('button', { name: 'Preview PDF' }).click()
    const previewPage = page.getByRole('img', { name: 'Document PDF preview page 1' })
    await expect(previewPage).toBeVisible()
    expect(await previewPage.evaluate((canvas: HTMLCanvasElement) => canvas.width)).toBeGreaterThan(500)
    const previewDownload = page.waitForEvent('download')
    await page.getByRole('link', { name: 'Download preview PDF' }).click()
    expect((await previewDownload).suggestedFilename()).toBe('SalesInvoice-preview.pdf')
    await page.getByRole('button', { name: 'Preview email' }).click()
    await expect(page.getByRole('heading', { name: 'Email preview' })).toBeVisible()
    await expect(page.getByText('Thank you. The total is ₱212.80.', { exact: true })).toBeVisible()
    expect(await balance()).toBe(starting)
    await capture(page, info.project.name + '-invoice-workstation')
    await page.getByRole('button', { name: 'Save & Send', exact: true }).click()
    await expect(page.getByRole('dialog')).toContainText('Credits to consume')
    await capture(page, info.project.name + '-invoice-confirmation')
    await page.getByRole('button', { name: 'Confirm Save & Send' }).click()
    await expect(page.getByRole('heading', { name: 'SI-000001', exact: true })).toBeVisible()
    await expect(page.getByText('Committed · Read-only')).toBeVisible()
    await expect(page.getByText('Accepted by development adapter').first()).toBeVisible({ timeout: 15_000 })
    await expect(page.getByRole('link', { name: /^SO-/ })).toBeVisible()
    const issuedDownload = page.waitForEvent('download')
    await page.getByRole('link', { name: 'Download issued PDF' }).click()
    const issuedPdf = await issuedDownload
    expect(issuedPdf.suggestedFilename()).toContain('SI-000001')
    await issuedPdf.saveAs(info.outputPath('issued-invoice.pdf'))
    await capture(page, info.project.name + '-issued-invoice')
    await expect(page.getByRole('button', { name: 'Resend email', exact: true })).toHaveCount(0)
    await expect(page.getByRole('region', { name: 'Transaction log' }).getByText('Accepted by development adapter')).toHaveCount(1)
    expect(await balance()).toBe(starting - 1)
    await expect(page.getByRole('link', { name: 'Create linked Credit Memo' })).toBeVisible()
    await page.goto('/portal/client/documents/CreditMemo/new')
    await chooseSearchOption(page, 'Customer', customer)
    await chooseSearchOption(page, 'Original Sales Invoice', { label: 'SI-000001 · ' + await page.getByLabel('Document date', { exact: true }).inputValue() })
    await expect(page.getByLabel('Currency', { exact: true })).toHaveValue('PHP')
    await page.getByRole('button', { name: 'Add SERVICE from source' }).click()
    await page.getByLabel('Quantity for line 1', { exact: true }).fill('1')
    await page.getByLabel('Adjustment reason').fill('One returned unit')
    await expect(page.getByLabel('Financial totals')).toContainText('106.4')
    await page.getByRole('button', { name: 'Save & Send', exact: true }).click()
    await page.getByRole('button', { name: 'Confirm Save & Send' }).click()
    await expect(page.getByRole('heading', { name: 'CM-000001', exact: true })).toBeVisible()
    await expect(page.getByText('Committed · Read-only')).toBeVisible()
    await expect(page.getByRole('region', { name: 'Related documents' }).getByRole('link', { name: 'SI-000001' })).toBeVisible()
    await expect(page.getByLabel('Structured electronic invoice', { exact: true })).toHaveCount(0)
    await expect(page.getByText('Accepted by development adapter').first()).toBeVisible({ timeout: 15_000 })
    expect(await balance()).toBe(starting - 2)
    await workspaceLink(page, 'Overview')
    await expect(page.getByRole('heading', { name: 'Company dashboard', exact: true })).toBeVisible()
    await expect(page.getByRole('heading', { name: 'Posted documents by business date' })).toBeVisible()
    await expect(page.getByRole('heading', { name: 'Recent activity', exact: true })).toBeVisible()
    await workspaceLink(page, 'Report Builder', 'Reports')
    await page.getByLabel('Transaction type', { exact: true }).selectOption('SalesInvoice')
    await page.getByRole('button', { name: 'Run report' }).click()
    await expect(page.getByRole('region', { name: 'Custom report results' })).toContainText('SI-000001')
    const customDownload = page.waitForEvent('download')
    await page.getByRole('link', { name: 'Export custom report to Excel' }).click()
    expect((await customDownload).suggestedFilename()).toBe('efiscal-custom-report.xlsx')
    await page.getByLabel('Report layout').selectOption('summary')
    await page.getByLabel('Group by').selectOption('month')
    await page.getByRole('button', { name: 'Run report' }).click()
    await expect(page.getByRole('region', { name: 'Custom report results' })).toContainText('212.8')
    for (const [type, number] of [['Sales Order', 'SO-000001'], ['Sales Invoice', 'SI-000001'], ['Credit Memo', 'CM-000001']]) {
      await workspaceLink(page, 'Transaction Reports', 'Reports')
      await page.getByRole('link', { name: type + ' report', exact: true }).click()
      const download = page.waitForEvent('download')
      await page.getByRole('link', { name: 'Export Excel', exact: true }).click()
      expect((await download).suggestedFilename()).toBe(type.replaceAll(' ', '') + '-register.xlsx')
      await page.getByRole('row').filter({ hasText: number }).getByRole('cell', { name: 'Buyer Company', exact: true }).dblclick()
      await expect(page.getByRole('heading', { name: number, exact: true })).toBeVisible()
      await expect(page).toHaveURL(/view=report/)
      await expect(page.getByText('Committed · Read-only')).toBeVisible()
      await expect(page.getByRole('button', { name: /^(Edit|Delete|Save Draft|Transmit to BIR)$/i })).toHaveCount(0)
    }
    await workspaceLink(page, 'Company Audit Trail', 'Reports')
    const auditTable = page.getByRole('table', { name: 'Company audit trail' })
    await page.getByLabel('Activity', { exact: true }).selectOption({ label: 'Record access' })
    await page.getByLabel('Search by user, action or transaction number').fill('CM-000001')
    await page.getByRole('button', { name: 'Search', exact: true }).click()
    await auditTable.getByRole('button', { name: 'View details', exact: true }).first().click()
    await expect(page.getByRole('dialog')).toContainText('Response status')
    await page.keyboard.press('Escape')
    const auditDownload = page.waitForEvent('download')
    await page.getByRole('button', { name: 'Export filtered audit to Excel' }).click()
    expect((await auditDownload).suggestedFilename()).toBe('efiscal-company-audit.xlsx')
    await expect(auditTable.getByRole('link', { name: 'CM-000001', exact: true }).first()).toBeVisible()
    await auditTable.getByRole('row').filter({ hasText: 'CM-000001' }).first()
      .getByRole('cell', { name: 'Synthetic Invoice Administrator', exact: true }).dblclick()
    await expect(page.getByRole('heading', { name: 'CM-000001', exact: true })).toBeVisible()
    await expect(page).toHaveURL(/view=report/)
    await workspaceLink(page, 'Company Audit Trail', 'Reports')
    await page.getByLabel('Activity', { exact: true }).selectOption('navigation')
    await page.getByLabel('Search by user, action or transaction number').fill('reports/SalesInvoice')
    await page.getByRole('button', { name: 'Search', exact: true }).click()
    await expect(auditTable.getByRole('row').filter({ hasText: 'reports/SalesInvoice' }).first()).toContainText('Synthetic Invoice Administrator')
    await workspaceLink(page, 'Email Delivery History', 'Settings')
    await expect(page.getByRole('region', { name: 'Delivery attempt history' })).toContainText('CM-000001')

    await workspaceLink(page, 'Sales Invoices')
    await page.getByRole('link', { name: 'Add Sales Invoice', exact: true }).click()
    const directBusinessDate = await page.getByLabel('Document date', { exact: true }).inputValue()
    await chooseSearchOption(page, 'Customer', customer)
    await chooseSearchOption(page, 'Item for line 1', item)
    await chooseSearchOption(page, 'Discount preset for line 1', discount)
    await page.getByRole('button', { name: 'Calculate totals' }).click()
    await expect(page.getByLabel('Amount for line 1', { exact: true })).toHaveText('106.40')
    await expect(page.getByLabel('Discount rate for line 1', { exact: true })).toHaveText('5%')
    await chooseSearchOption(page, 'Discount preset for line 1', { label: 'No Discount' })
    await page.getByRole('button', { name: 'Calculate totals' }).click()
    await expect(page.getByLabel('Financial totals')).toContainText('112')
    await page.getByRole('button', { name: 'Save & Send', exact: true }).click()
    await page.getByRole('button', { name: 'Confirm Save & Send' }).click()
    await expect(page.getByRole('heading', { name: 'SI-000002', exact: true })).toBeVisible()
    const structuredPath = company + '/documents/SalesInvoice/' + page.url().split('/').at(-1) + '/structured'
    const structured = await page.request.get(structuredPath)
    expect(structured.ok(), await structured.text()).toBeTruthy()
    expect((await structured.json()).data.fiscalSnapshot.totals.total).toBe('112')
    const canonicalJson = await page.request.get(structuredPath + '/download')
    expect(canonicalJson.headers()['content-disposition']).toContain('attachment')
    expect((await canonicalJson.json()).schemaVersion).toBe('embm-invoice-v1')
    await expect(page.getByLabel('Structured electronic invoice', { exact: true })).toHaveCount(0)
    expect(await balance()).toBe(starting - 3)
    await page.goto('/portal/client/reporting')
    await expect(page.getByRole('heading', { name: 'BIR Reporting Preparation', level: 2 })).toBeVisible({ timeout: 15_000 })
    await expect(page.getByRole('table')).not.toContainText('SO-000001')
    const reportRow = page.getByRole('row').filter({ hasText: 'SI-000002' })
    await reportRow.getByRole('button', { name: 'Prepare', exact: true }).click()
    await expect(page.getByRole('region', { name: 'Preparation evidence' })).toContainText('embm-preparation-v1')
    await reportRow.getByRole('button', { name: 'Run local simulation' }).click()
    await expect(reportRow).toContainText('Local simulation validated')
    await expect(reportRow).toContainText('Not submitted')
    expect(await balance()).toBe(starting - 3)
    await capture(page, info.project.name + '-reporting-preparation')
    await workspaceLink(page, 'Data Portability', 'BIR Compliance')
    await page.getByLabel('From business date', { exact: true }).fill(directBusinessDate)
    await page.getByLabel('Through business date', { exact: true }).fill(directBusinessDate)
    await page.getByRole('button', { name: 'Generate export' }).click()
    await expect(page.getByRole('status')).toContainText('Export ready')
    const archiveDownload = page.waitForEvent('download')
    const downloadArchive = page.getByRole('button', { name: 'Download ZIP' })
    await expect(downloadArchive).toHaveCSS('white-space', 'nowrap')
    await downloadArchive.click()
    expect((await archiveDownload).suggestedFilename()).toMatch(/^efiscal-export-.*\.zip$/)
    await capture(page, info.project.name + '-taxpayer-export')
    await workspaceLink(page, 'Regulatory Authorizations', 'BIR Compliance')
    await page.getByRole('button', { name: 'Submit authorization evidence', exact: true }).click()
    await page.getByLabel('Covered branch').selectOption({ index: 1 })
    await page.getByLabel('Documented reference').fill('000123')
    await page.getByLabel('Issuing authority').fill('Synthetic issuing authority')
    await page.getByLabel('Solution', { exact: true }).fill('EMBM eFiscal')
    await page.getByLabel('Solution version').fill('development')
    await page.getByLabel('Documented scope').fill('Synthetic evidence workflow')
    await page.getByLabel('Effective from').fill('2026-01-01')
    await page.getByLabel('Evidence file', { exact: false }).setInputFiles({
      name: 'synthetic.json', mimeType: 'application/json', buffer: Buffer.from('{"synthetic":true}'),
    })
    await page.getByRole('button', { name: 'Send for review', exact: true }).click()
    const authorization = page.getByRole('row').filter({ hasText: '000123' })
    await expect(authorization).toContainText('Awaiting review')
    await authorization.getByRole('button', { name: 'View history' }).click()
    await expect(page.getByRole('heading', { name: 'Version 1 · 000123' })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Record review' })).toHaveCount(0)
    const evidenceDownload = page.getByRole('link', { name: 'Download synthetic.json' })
    const download = await page.request.get((await evidenceDownload.getAttribute('href'))!)
    expect(download.ok()).toBeTruthy()
    expect(await download.json()).toEqual({ synthetic: true })
    expect(await balance()).toBe(starting - 3)
    await capture(page, info.project.name + '-regulatory-authorizations')
    const reviewerEmail = 'reviewer-' + suffix() + '@example.test'
    await workspaceLink(owner, 'Users & Access', 'Settings')
    await owner.getByLabel('Invite Email').fill(reviewerEmail)
    await owner.getByLabel('Assigned Role').selectOption('regulatory-reviewer')
    await owner.getByRole('checkbox', { name: 'DOCS · Synthetic Invoice Company' }).check()
    await owner.getByRole('button', { name: 'Send invitation' }).click()
    await expect(owner.getByRole('table', { name: 'Team invitations' }).getByText(reviewerEmail)).toBeVisible()
    await page.getByRole('button', { name: 'Sign Out' }).click()
    await expect(page).toHaveURL(/\/sign-in$/)
    await page.goto(await emailLink(reviewerEmail, 'Your eFiscal invitation'))
    await page.getByLabel('Full name').fill('Synthetic Regulatory Reviewer')
    await page.getByLabel('Mobile number').fill('09000000000')
    const reviewerPassword = randomUUID()
    await page.getByLabel('New password', { exact: true }).fill(reviewerPassword)
    await page.getByLabel('Confirm new password').fill(reviewerPassword)
    await page.getByRole('checkbox', { name: /acknowledge the development terms/ }).check()
    await page.getByRole('checkbox', { name: /acknowledge the development privacy/ }).check()
    await page.getByRole('button', { name: 'Create account and accept' }).click()
    await expect(page.getByRole('heading', { name: 'Invitation accepted' })).toBeVisible()
    await signIn(page, reviewerEmail, reviewerPassword)
    await showWorkspaceNavigation(page)
    await page.getByLabel('Company File', { exact: true }).selectOption({ label: 'DOCS · Synthetic Invoice Company' })
    await workspaceLink(page, 'Regulatory Authorizations', 'BIR Compliance')
    await expect(page.getByRole('button', { name: 'Submit authorization evidence', exact: true })).toHaveCount(0)
    await authorization.getByRole('button', { name: 'View history' }).click()
    await expect(page.getByRole('heading', { name: 'Version 1 · 000123' })).toBeVisible()
    await page.getByLabel('Review action').selectOption('ReviewAccepted')
    await page.getByLabel('Review reason').fill('Synthetic evidence reviewed.')
    await page.getByRole('button', { name: 'Record review' }).click()
    await expect(authorization).toContainText('Accept evidence for internal review')
    expect(await page.evaluate(() => [localStorage.length, sessionStorage.length])).toEqual([0, 0])
    expect(faults).toEqual([])
    await page.close()
  })


  test('publishes a reviewed connector and connects accounting and store source orders', async ({ page, browser }, info) => {
    test.setTimeout(150_000)
    page.setDefaultTimeout(15_000)
    const vendorEmail = process.env.EFISCAL_PHASE7_VENDOR_EMAIL
    const vendorPassword = process.env.EFISCAL_PHASE7_VENDOR_PASSWORD
    test.skip(!vendorEmail || !vendorPassword, 'Set the local Connector Builder fixture credentials.')
    const faults: string[] = []
    async function inspect(target: Page) {
      target.on('pageerror', error => faults.push(error.message))
      target.on('response', response => { if (response.status() >= 500) faults.push(response.url() + ': ' + response.status()) })
      const cdp = await target.context().newCDPSession(target)
      await cdp.send('Log.enable')
      cdp.on('Log.entryAdded', ({ entry }) => { if (entry.level === 'error' && !entry.text.includes('401')) faults.push(entry.text) })
    }
    await inspect(page)
    const tag = 'e2e-' + suffix()
    const name = 'Synthetic Accounts ' + tag
    const vendorContext = await browser.newContext({ baseURL: info.project.use.baseURL, viewport: page.viewportSize()!,
      hasTouch: info.project.name !== 'desktop', isMobile: info.project.name === 'mobile' })
    try {
      const vendor = await vendorContext.newPage()
      vendor.setDefaultTimeout(15_000)
      await inspect(vendor)
      await vendor.goto('/admin/sign-in')
      await vendor.getByLabel('Administrator email').fill(vendorEmail!)
      await vendor.getByLabel('Password', { exact: true }).fill(vendorPassword!)
      await vendor.getByRole('button', { name: 'Sign In', exact: true }).click()
      await vendor.getByRole('link', { name: 'Platform Administration', exact: true }).click()
      await vendor.getByRole('link', { name: 'Regulatory Compliance', exact: true }).click()
      await expect(vendor.getByRole('heading', { name: 'ESP Accreditation' })).toBeVisible()
      await vendor.getByRole('button', { name: 'Accreditation Readiness', exact: true }).click()
      await expect(vendor.getByText('Electronic invoice integrity', { exact: true })).toBeVisible()
      await vendor.getByRole('button', { name: 'Material Change Reviews', exact: true }).click()
      await vendor.getByRole('button', { name: 'Add record', exact: true }).click()
      await vendor.getByLabel('Record key').fill('change-' + tag)
      await vendor.getByLabel('Title', { exact: true }).fill('Synthetic reporting change ' + tag)
      await vendor.getByLabel('Affected solution version').fill('development')
      await vendor.getByLabel('Regulatory impact assessment').fill('Review effect on local reporting evidence.')
      await vendor.getByRole('button', { name: 'Save version' }).click()
      await expect(vendor.getByRole('status')).toContainText('Version recorded.')
      await vendor.getByRole('button', { name: 'Regulatory Requirements', exact: true }).click()
      await expect(vendor.getByRole('heading', { name: 'Regulatory Requirements', exact: true })).toBeVisible()
      await vendor.getByRole('link', { name: 'Regulatory Schema Registry', exact: true }).click()
      await expect(vendor.getByRole('heading', { name: 'Canonical schemas' })).toBeVisible()
      await expect(vendor.getByText('embm-invoice-v1', { exact: true })).toBeVisible()
      await expect(vendor.getByText('embm-reporting-simulation-v1', { exact: true })).toBeVisible()
      await expect(vendor.getByText('Disabled. Verified official specifications are pending.')).toHaveCount(2)
      await vendor.getByRole('link', { name: 'BIR API Configuration', exact: true }).click()
      const governance = vendor.getByRole('region', { name: 'Aggregate development governance' })
      await expect(governance).toContainText('Generated taxpayer exports')
      await expect(governance).toContainText('Open legal holds')
      await capture(vendor, info.project.name + '-regulatory-monitoring')
      await vendor.getByRole('link', { name: 'Platform Administration', exact: true }).click()
      await vendor.getByRole('link', { name: 'Universal API Connector Builder' }).click()
      await vendor.getByRole('link', { name: 'Create connector' }).click()
      await vendor.getByLabel('Connector code', { exact: true }).fill(tag)
      await vendor.getByLabel('Platform name', { exact: true }).fill(name)
      await vendor.getByLabel('Platform description', { exact: true }).fill('Synthetic accounting source orders for an invoicing company.')
      await vendor.getByLabel('Execution adapter').selectOption('mock-accounting')
      await vendor.getByText('Authentication definitions', { exact: true }).click()
      await vendor.getByRole('checkbox', { name: 'Synthetic Authorization' }).check()
      await vendor.getByText('Capabilities', { exact: true }).click()
      for (const capability of ['Discover Company Files', 'Sales Order Read', 'Sales Order Line Read', 'Invoice Order Link', 'Partial Invoicing']) {
        await vendor.getByRole('checkbox', { name: capability, exact: true }).check()
        await vendor.getByLabel(capability + ' verification', { exact: true }).selectOption('Development Verified')
      }
      await vendor.getByRole('button', { name: 'Create draft configuration', exact: true }).click()
      await expect(vendor.getByRole('heading', { name: 'Import API specification' })).toBeVisible()
      const schema = { type: 'object', required: ['id'], properties: { id: { type: 'string' } } }
      const response = { description: 'Synthetic response', content: { 'application/json': { schema } } }
      const spec = {
        openapi: '3.1.0', info: { title: 'Synthetic account order API', version: '1' }, servers: [{ url: 'https://example.com' }],
        paths: { '/orders': { get: { responses: { '200': response } } } },
      }
      await vendor.getByLabel('API specification file').setInputFiles({ name: 'synthetic-openapi.json', mimeType: 'application/json', buffer: Buffer.from(JSON.stringify(spec)) })
      await vendor.getByRole('button', { name: 'Upload specification' }).click()
      await expect(vendor.getByRole('region', { name: 'Imported API operations' })).toContainText('/orders')
      await vendor.getByRole('button', { name: 'Validate configuration' }).click()
      await expect(vendor.getByText('Configuration valid', { exact: true })).toBeVisible()
      await capture(vendor, info.project.name + '-connector-review')
      await vendor.getByRole('button', { name: 'Approve development version' }).click()
      await vendor.getByRole('button', { name: 'Publish development connector' }).click()
      await expect(vendor.getByText('Published', { exact: true })).toBeVisible()
    } finally {
      await vendorContext.close()
    }

    await register(page, 'connect-' + suffix() + '@example.test', randomUUID(), 'b2b')
    await page.getByRole('button', { name: 'Continue to checkout' }).click()
    await page.getByRole('button', { name: 'Simulate successful payment' }).click()
    await page.getByRole('link', { name: 'Open client workspace' }).click()
    await createCompany(page, 'CONNECT', 'Synthetic Connect Company')
    const { active } = await (await page.request.get('/api/workspace')).json()
    const company = '/api/workspace/' + active.subscriberId + '/companies/' + active.companyId
    const token = (await (await page.request.get('/api/auth/csrf')).json()).token
    async function createRecord(kind: string, code: string, name: string, data: object) {
      const response = await page.request.post(company + '/master-data/' + kind, {
        data: { code, name, active: true, data }, headers: { 'X-EFiscal-CSRF': token },
      })
      expect(response.ok(), await response.text()).toBeTruthy()
      return (await response.json()).id
    }
    const unit = await createRecord('units', 'EA', 'Each', { symbol: 'ea' })
    const vat = await createRecord('tax-groups', 'VAT', 'Domestic VAT', { classification: 'VATable', treatment: 'Exclusive',
      rounding: 'HalfAway', effectiveFrom: '2026-01-01', companyAuthorized: true, authority: 'PH-NIRC-STANDARD-VAT',
      components: [{ kind: 'VAT', basis: 'NetSales', rate: '12' }] })
    const item = await createRecord('items', 'SERVICE', 'Company Service', { itemType: 'Services', price: '100', unit, taxGroup: vat })
    const customer = await createRecord('customers', 'BUYER', 'Company Buyer', {
      classification: 'Corporate', registeredName: 'Company Buyer', email: 'company-buyer@example.test',
    })
    const wallet = '/api/billing/subscribers/' + active.subscriberId + '/summary'
    const starting = (await (await page.request.get(wallet)).json()).wallet.available
    await workspaceLink(page, 'Integration Marketplace', 'Integrations')
    await page.getByRole('tab', { name: 'E-commerce', exact: true }).click()
    await expect(page.getByRole('heading', { name: 'Shopee Philippines' })).toBeVisible()
    await expect(page.getByRole('heading', { name: 'MYOB Business' })).toHaveCount(0)
    await page.getByRole('tab', { name: 'Accounting', exact: true }).click()
    await capture(page, info.project.name + '-integration-marketplace')
    await page.getByLabel('Search integrations').fill(name)
    await page.getByRole('link', { name: 'Connection guide for ' + name }).click()
    await expect(page.getByRole('heading', { name, exact: true })).toBeVisible()

    async function activate(resource: string, commerce: boolean) {
      await page.getByRole('button', { name: 'Authorize simulated account' }).click()
      await page.getByLabel(commerce ? 'External store' : 'External company file', { exact: true }).selectOption({ label: resource })
      await page.getByRole('button', { name: 'Bind to this eFiscal company' }).click()
      await page.getByRole('link', { name: 'Continue to test and mapping' }).click()
      await page.getByRole('button', { name: 'Test connection' }).click()
      await expect(page.getByText('Mapping Required', { exact: true })).toBeVisible()
      await chooseSearchOption(page, 'Company customer', customer)
      await chooseSearchOption(page, 'Company item', item)
      await page.getByLabel('Company base unit', { exact: true }).selectOption(unit)
      await page.getByRole('button', { name: 'Save mapping version' }).click()
      await page.getByRole('button', { name: 'Activate connection' }).click()
      await expect(page.getByText('Connected', { exact: true })).toBeVisible()
    }
    await approveMarketplaceIntegration(page, tag)
    await page.reload()
    await page.getByRole('link', { name: 'Set up approved connection', exact: true }).click()
    await activate('Manila Company File', false)
    await page.getByLabel('External Sales Order number').fill('1001')
    await page.getByRole('button', { name: 'Find Sales Orders' }).click()
    await page.getByText('EXT-SO-MNL-1001 · Open', { exact: true }).click()
    await page.getByRole('link', { name: 'Use in Sales Invoice' }).click()
    await expect(page.getByLabel('Quantity for line 1')).toHaveValue('5')
    await expect(page.getByText(/EXT-SO-MNL-1001/)).toBeVisible()

    await workspaceLink(page, 'Integration Marketplace', 'Integrations')
    await page.getByRole('tab', { name: 'E-commerce', exact: true }).click()
    await page.getByLabel('Search integrations').fill('Development Commerce')
    await page.getByRole('link', { name: 'Connection guide for Development Commerce' }).click()
    await approveMarketplaceIntegration(page, 'development-commerce')
    await page.reload()
    await page.getByRole('link', { name: 'Set up approved connection', exact: true }).click()
    await activate('Manila Store', true)
    const storeConnectionUrl = page.url()
    await workspaceLink(page, 'My Connections', 'Integrations')
    const connections = page.getByRole('region', { name: 'Company connections' })
    await page.getByLabel('Connection type').selectOption('Store')
    await expect(connections).toContainText('Manila Store')
    await expect(connections).not.toContainText('Manila Company File')
    await page.getByLabel('Connection type').selectOption('CompanyFile')
    await expect(connections).toContainText('Manila Company File')
    await expect(connections).not.toContainText('Manila Store')
    await page.goto(storeConnectionUrl)
    await page.getByRole('button', { name: 'Retrieve marketplace orders' }).click()
    await expect(page.getByRole('status')).toContainText('3 imported')
    await page.getByRole('link', { name: 'Open Source Orders' }).click()
    await expect(page.getByRole('link', { name: 'SHOP-MNL-1001' })).toBeVisible()
    await capture(page, info.project.name + '-source-orders')
    await page.getByRole('link', { name: 'SHOP-MNL-1001' }).click()
    await expect(page.getByText('Source shipping charge ₱25.00')).toBeVisible()
    await page.getByRole('link', { name: 'Use in Sales Invoice' }).click()
    await expect(page.getByLabel('Quantity for line 1')).toHaveValue('5')
    await expect(page.getByText(/SHOP-MNL-1001/)).toBeVisible()
    expect((await (await page.request.get(wallet)).json()).wallet.available).toBe(starting)
    expect((await page.request.get('/api/vendor/connectors')).status()).toBe(403)
    const registerResponse = await (await page.request.get(company + '/documents/SalesInvoice/register')).json()
    expect(registerResponse.items).toEqual([])
    await capture(page, info.project.name + '-invoice-from-store')
    expect(faults).toEqual([])
  })


  test('maps fields, tests the sandbox and verifies accounting identities from committed documents', async ({ page, browser }, info) => {
    test.setTimeout(150_000)
    page.setDefaultTimeout(15_000)
    const vendorEmail = process.env.EFISCAL_PHASE7_VENDOR_EMAIL
    const vendorPassword = process.env.EFISCAL_PHASE7_VENDOR_PASSWORD
    test.skip(!vendorEmail || !vendorPassword, 'Set the local Connector Builder fixture credentials.')
    const faults: string[] = []
    async function inspect(target: Page) {
      const cdp = await target.context().newCDPSession(target)
      await cdp.send('Log.enable')
      cdp.on('Log.entryAdded', ({ entry }) => { if (entry.level === 'error' && !entry.text.includes('401')) faults.push(entry.text) })
      target.on('pageerror', error => faults.push(error.message))
      target.on('response', response => { if (response.status() >= 500) faults.push(response.url() + ': ' + response.status()) })
    }
    await inspect(page)
    const label = 'Invoice defaults ' + suffix()
    const vendorContext = await browser.newContext({ baseURL: info.project.use.baseURL, viewport: page.viewportSize()!,
      hasTouch: info.project.name !== 'desktop', isMobile: info.project.name === 'mobile' })
    try {
      const vendor = await vendorContext.newPage()
      vendor.setDefaultTimeout(15_000)
      await inspect(vendor)
      await vendor.goto('/admin/sign-in')
      await vendor.getByLabel('Administrator email').fill(vendorEmail!)
      await vendor.getByLabel('Password', { exact: true }).fill(vendorPassword!)
      await vendor.getByRole('button', { name: 'Sign In', exact: true }).click()
      await vendor.getByRole('link', { name: 'Platform Administration', exact: true }).click()
      await vendor.getByRole('link', { name: 'Universal API Connector Builder' }).click()
      await vendor.getByRole('link', { name: 'Mapping templates', exact: true }).click()
      await vendor.getByLabel('Template name').fill(label)
      await vendor.getByLabel('Template connector version').selectOption({ label: 'Development Accounting · v2' })
      await vendor.getByRole('button', { name: 'Publish mapping template' }).click()
      await expect(vendor.getByRole('status')).toContainText('Vendor template published')
      await vendor.getByRole('link', { name: 'API sandbox', exact: true }).click()
      await vendor.getByLabel('Sandbox connector version').selectOption({ label: 'Development Accounting · v2' })
      await vendor.getByLabel('Approved endpoint').selectOption({ label: 'GET /v1/accounting/status · ExternalDocumentStatusRead' })
      await vendor.getByText('Preview sanitized request', { exact: true }).click()
      await vendor.getByRole('button', { name: 'Execute sandbox request' }).click()
      await expect(vendor.getByText('Confirmed', { exact: true })).toBeVisible()
      await capture(vendor, info.project.name + '-api-sandbox')
    } finally { await vendorContext.close() }

    await register(page, 'sync-' + suffix() + '@example.test', randomUUID(), 'b2b')
    await page.getByRole('button', { name: 'Continue to checkout' }).click()
    await page.getByRole('button', { name: 'Simulate successful payment' }).click()
    await page.getByRole('link', { name: 'Open client workspace' }).click()
    await createCompany(page, 'SYNC', 'Synthetic Accounting Company')
    const { active } = await (await page.request.get('/api/workspace')).json()
    const company = '/api/workspace/' + active.subscriberId + '/companies/' + active.companyId
    const proof = (await (await page.request.get('/api/auth/csrf')).json()).token
    async function mutate(path: string, data?: object, method = 'POST') {
      const response = await page.request.fetch(path, { method, data, headers: { 'X-EFiscal-CSRF': proof } })
      expect(response.ok(), await response.text()).toBeTruthy()
      return response.json()
    }
    const record = (kind: string, code: string, name: string, data: object) =>
      mutate(company + '/master-data/' + kind, { code, name, active: true, data })
    const unit = (await record('units', 'EA', 'Each', { symbol: 'ea' })).id
    const taxGroup = (await record('tax-groups', 'VAT', 'Domestic VAT', { classification: 'VATable', treatment: 'Exclusive',
      rounding: 'HalfAway', effectiveFrom: '2026-01-01', companyAuthorized: true, authority: 'PH-NIRC-STANDARD-VAT',
      components: [{ kind: 'VAT', basis: 'NetSales', rate: '12' }] })).id
    const customer = (await record('customers', 'BUYER', 'Buyer company', { classification: 'Corporate', registeredName: 'Buyer company',
      email: 'mock-purchaser@example.test' })).id
    const item = (await record('items', 'SERVICE', 'Company service', { itemType: 'Services', unit, price: '100', taxGroup })).id
    await mutate(company + '/configuration/sender', { expectedRevision: 0, profile: {
      senderName: 'Sandbox sender', senderEmail: 'sender@example.test', provider: 'platform', cc: [], bcc: [],
    } }, 'PUT')

    const connect = company + '/connect'
    await approveMarketplaceIntegration(page, 'development-accounting')
    const declared = await mutate(connect + '/catalog/development-accounting/authorize')
    const link = await mutate(connect + '/connections', { versionId: declared.versionId, proof: declared.proof, resourceId: 'sample-company-mnl',
      name: 'Accounting fixture', branchId: active.branchId })
    const connection = connect + '/connections/' + link.id
    await mutate(connection + '/test', { scenario: 'success' })
    await mutate(connection + '/mapping', { customerId: customer, itemId: item, unitId: unit, expectedVersion: 0 }, 'PUT')
    await mutate(connection + '/activate')
    await workspaceLink(page, 'Reference Mapping', 'Integrations')
    await page.getByLabel('Reference connection').selectOption(link.id)
    await page.getByLabel('Reference type').selectOption('Tax')
    await page.getByLabel('Company reference').selectOption(taxGroup)
    await page.getByLabel('External identifier').selectOption('VAT12')
    await page.getByRole('button', { name: 'Save reference mapping' }).click()
    await expect(page.getByRole('status')).toContainText('Reference mapping saved')

    await workspaceLink(page, 'Field Mapping', 'Integrations')
    await page.getByLabel('Mapping profile name').fill('Invoice field mapping')
    await page.getByLabel('Mapping connection').selectOption(link.id)
    await page.getByRole('button', { name: 'Create mapping profile' }).click()
    await page.getByLabel('Published vendor template').selectOption({ label: label + ' · v1' })
    await page.getByRole('button', { name: 'Copy to company' }).click()
    await expect(page.getByText('v1 · Validated', { exact: true })).toBeVisible()
    await page.getByLabel('Search fields').fill('Custom header fields')
    await page.getByLabel('Custom header fields transformation', { exact: true }).selectOption('object')
    await page.getByLabel('Custom header fields source', { exact: true }).selectOption('remarks')
    await page.getByRole('button', { name: 'Preview mapped payload' }).click()
    await expect(page.getByText('Mapping valid', { exact: true })).toBeVisible()
    await page.getByText('Transformed payload', { exact: true }).click()
    await expect(page.locator('details[open] pre').filter({ hasText: 'customHeader' })).toContainText('"customHeader": "[redacted]"')
    await page.getByLabel('Field scope').selectOption('Line')
    await page.getByLabel('Search fields').fill('External discount code')
    await expect(page.getByLabel('External discount code transformation', { exact: true })).toHaveValue('reference')
    await page.getByLabel('External discount code transformation', { exact: true }).selectOption('omit')
    await page.getByLabel('Search fields').fill('description')
    await page.getByLabel('Description transformation', { exact: true }).selectOption('trim')
    await page.getByRole('button', { name: 'Validate mapping', exact: true }).click()
    await expect(page.getByText('Mapping valid', { exact: true })).toBeVisible()
    await capture(page, info.project.name + '-field-designer')
    await page.getByRole('button', { name: 'Save mapping version' }).click()
    await page.getByRole('button', { name: 'Activate version 2' }).click()
    await expect(page.getByText('v2 · Active', { exact: true })).toBeVisible()
    const outboundId = page.url().split('/').at(-1)
    await workspaceLink(page, 'Synchronization Center', 'Integrations')
    await page.getByLabel('Destination branch').selectOption(active.branchId)
    await page.getByLabel('Outbound mapping profile').selectOption(outboundId!)
    await page.getByRole('button', { name: 'Save accounting destination' }).click()
    await expect(page.getByRole('status')).toContainText('Accounting destination saved')

    const fields = await (await page.request.get(connect + '/mapping-fields/Outbound')).json()
    for (const [kind, scenario] of [['SalesOrder', 'Normal'], ['CreditMemo', 'UncertainAfterWrite']]) {
      const path = connect + '/mapping-profiles'
      const profile = await mutate(path, { connectionId: link.id, name: kind + ' field mapping', documentType: kind, direction: 'Outbound' })
      await mutate(path + '/' + profile.id + '/versions', { rules: fields.defaults, expectedVersion: 0 })
      await mutate(path + '/' + profile.id + '/activate', { version: 1 })
      await mutate(connect + '/accounting/destinations', { profileId: profile.id, branchId: active.branchId, documentType: kind,
        enabled: true, automatic: true, scenario }, 'PUT')
    }
    const wallet = '/api/billing/subscribers/' + active.subscriberId + '/summary'
    const before = (await (await page.request.get(wallet)).json()).wallet.available

    await workspaceLink(page, 'Sales Orders')
    await page.getByRole('link', { name: 'Add Sales Order', exact: true }).click()
    await chooseSearchOption(page, 'Customer', customer)
    await chooseSearchOption(page, 'Item for line 1', item)
    await page.getByRole('button', { name: 'Calculate totals' }).click()
    await page.getByRole('button', { name: 'Save', exact: true }).click()
    await expect(page.getByText('ACCT-SO-000001', { exact: true }).first()).toBeVisible({ timeout: 18_000 })
    await page.getByRole('link', { name: 'Create invoice from order' }).click()
    await page.getByRole('button', { name: 'Add SERVICE from source' }).click()
    await page.getByRole('button', { name: 'Calculate totals' }).click()
    await page.getByRole('button', { name: 'Save & Send', exact: true }).click()
    await page.getByRole('button', { name: 'Confirm Save & Send' }).click()
    await expect(page.getByText('ACCT-SI-000001', { exact: true }).first()).toBeVisible({ timeout: 18_000 })
    await capture(page, info.project.name + '-synced-invoice')
    await page.getByRole('link', { name: 'Create linked Credit Memo' }).click()
    await page.getByRole('button', { name: 'Add SERVICE from source' }).click()
    await page.getByLabel('Adjustment reason').fill('Synthetic return')
    await page.getByRole('button', { name: 'Calculate totals' }).click()
    await page.getByRole('button', { name: 'Save & Send', exact: true }).click()
    await page.getByRole('button', { name: 'Confirm Save & Send' }).click()
    await page.getByRole('button', { name: 'Verify external outcome' }).click({ timeout: 18_000 })
    await expect(page.getByText('ACCT-CM-000001', { exact: true }).first()).toBeVisible({ timeout: 18_000 })
    await workspaceLink(page, 'Synchronization Center', 'Integrations')
    await page.getByLabel('Synchronization status').selectOption('Synchronized')
    await expect(page.getByRole('region', { name: 'Synchronization jobs' })).toContainText('ACCT-CM-000001')
    expect((await (await page.request.get(wallet)).json()).wallet.available).toBe(before - 2)
    await capture(page, info.project.name + '-synchronization-center')
    expect(faults).toEqual([])
  })

  test('master data import, versioned tax setup, and read-only financial preview', async ({ page }, info) => {
    const faults: string[] = []
    const cdp = await page.context().newCDPSession(page)
    await cdp.send('Log.enable')
    cdp.on('Log.entryAdded', ({ entry }) => {
      if (entry.level === 'error' && !entry.text.includes('401')) faults.push(entry.text)
    })
    page.on('pageerror', error => faults.push(error.message))
    page.on('response', response => { if (response.status() >= 500) faults.push(response.url() + ': ' + response.status()) })
    const email = 'master-data-' + suffix() + '@example.test'
    await register(page, email, randomUUID(), 'b2b')
    execFileSync('dotnet', [fixtureApi(), '--provision-dev', email], {
      env: { ...process.env, ASPNETCORE_ENVIRONMENT: 'Development' }, stdio: 'pipe',
    })
    await page.reload()
    await createCompany(page, 'MASTER', 'Synthetic Master Data Company')
    await workspaceLink(page, 'Master Data')
    await expect(page.getByRole('heading', { name: 'Customers', exact: true })).toBeVisible()
    await page.getByRole('button', { name: 'Add Customer', exact: true }).click()
    const customer = page.getByRole('dialog', { name: 'New Customer' })
    await customer.getByLabel('Code', { exact: true }).fill('CON-01')
    await customer.getByLabel('Name', { exact: true }).fill('Synthetic Consumer')
    await customer.getByLabel('Customer classification', { exact: true }).selectOption('Individual')
    await customer.getByText('Additional details', { exact: true }).click()
    const registered = customer.getByLabel('Registered address', { exact: true })
    const billing = customer.getByLabel('Billing address', { exact: true })
    const shipping = customer.getByLabel('Shipping address', { exact: true })
    await registered.fill('Synthetic registered address')
    await shipping.fill('Separate synthetic shipping address')
    await customer.getByRole('checkbox', { name: 'Billing address same as registered address' }).check()
    const sameShipping = customer.getByRole('checkbox', { name: 'Shipping address same as registered address' })
    await sameShipping.check()
    await registered.fill('Updated synthetic registered address')
    await expect(billing).toHaveValue('Updated synthetic registered address')
    await expect(shipping).toHaveValue('Updated synthetic registered address')
    await sameShipping.uncheck()
    await expect(shipping).toHaveValue('Separate synthetic shipping address')
    await customer.getByRole('button', { name: 'Create record' }).click()
    await expect(page.getByText('Record created.', { exact: true })).toBeVisible()
    await page.getByText('Additional details', { exact: true }).click()
    await expect(page.getByLabel('Billing address', { exact: true })).toHaveValue('Updated synthetic registered address')
    await expect(page.getByLabel('Shipping address', { exact: true })).toHaveValue('Separate synthetic shipping address')
    await page.getByRole('button', { name: 'Close record' }).click()

    const transfers = page.getByRole('button', { name: 'Import & Export', exact: true })
    await transfers.click()
    await page.getByRole('menuitem', { name: 'Import', exact: true }).click()
    const template = page.waitForEvent('download')
    await page.getByRole('button', { name: 'Generate Excel template' }).click()
    expect((await template).suggestedFilename()).toBe('customers-template.xlsx')
    await page.getByLabel('Import from file (CSV or XLSX, up to 2 MB)').setInputFiles({
      name: 'customers.csv', mimeType: 'text/csv', buffer: Buffer.from('code,name,classification\nIMPORT-02,Imported Consumer,Individual\n'),
    })
    await page.getByRole('button', { name: 'Validate file' }).click()
    await expect(page.getByText('1 of 1 rows passed validation.')).toBeVisible()
    await expect(page.getByRole('row', { name: /Imported Consumer/ })).toHaveCount(0)
    await page.getByRole('button', { name: 'Confirm import' }).click()
    await expect(page.getByText('1 record imported.', { exact: true })).toBeVisible()
    await page.getByLabel('Search by code or name').fill('IMPORT-02')
    await expect(page.getByRole('row', { name: /Imported Consumer/ })).toBeVisible()
    const download = page.waitForEvent('download')
    await transfers.click()
    await page.getByRole('menuitem', { name: 'Export Excel', exact: true }).click()
    expect((await download).suggestedFilename()).toBe('customers-export.xlsx')
    await capture(page, info.project.name + '-master-customers')

    async function form(kind: string, newName: string, code: string, name: string) {
      await page.getByLabel('Master data area').selectOption(kind)
      await page.getByRole('button', { name: 'Add ' + newName, exact: true }).click()
      const pane = page.getByRole('region', { name: 'New ' + newName })
      await pane.getByLabel('Code', { exact: true }).fill(code)
      await pane.getByLabel('Name', { exact: true }).fill(name)
      return pane
    }
    async function save() {
      await page.getByRole('button', { name: 'Create record' }).click()
      await expect(page.getByText('Record created.', { exact: true })).toBeVisible()
    }
    await form('units', 'Unit of Measure', 'EA', 'Each')
    await save()

    const tax = await form('tax-groups', 'Tax Group', 'STD-VAT', 'Standard domestic VAT')
    await tax.getByLabel('VAT preset').selectOption('exclusive')
    await tax.getByRole('button', { name: 'Load VAT preset' }).click()
    await expect(tax.getByLabel('Price treatment')).toHaveCount(0)
    await expect(tax.getByLabel('Rate (%)')).toHaveValue('12')
    await expect(tax.getByLabel('Active record')).not.toBeChecked()
    await expect(tax.getByLabel('Authorize this verified rule for the company')).not.toBeChecked()
    await tax.getByLabel('Code', { exact: true }).fill('STD-VAT')
    await tax.getByLabel('Name', { exact: true }).fill('Standard domestic VAT')
    await tax.getByLabel('Active record').check()
    await tax.getByLabel('Classification', { exact: true }).selectOption('VATable')
    await tax.getByLabel('Rounding', { exact: true }).selectOption('HalfAway')
    await tax.getByLabel('Regulatory template', { exact: true }).selectOption('PH-NIRC-STANDARD-VAT')
    await tax.getByLabel('Authorize this verified rule for the company').check()
    await tax.getByLabel('Component type').selectOption('VAT')
    await tax.getByLabel('Rate (%)').fill('12')
    await save()
    await expect(page.getByRole('row', { name: /Authorized for preview/ })).toBeVisible()
    await capture(page, info.project.name + '-master-tax')

    const item = await form('items', 'Item or Service', 'SERVICE-01', 'Synthetic Invoice Service')
    await item.getByLabel('Item type', { exact: true }).selectOption('Services')
    await chooseSearchOption(item, 'Base unit', { label: 'EA · Each' })
    await item.getByLabel('Default selling price', { exact: true }).fill('125.50')
    await chooseSearchOption(item, 'Default VAT code', { label: 'STD-VAT · Standard domestic VAT' })
    await save()

    await page.getByLabel('Master data area').selectOption('discount-groups')
    for (const [authority, category] of [['PH-SC-MEDICINE', 'SeniorCitizen'], ['PH-PWD-MEDICINE', 'PWD']]) {
      await page.getByRole('button', { name: 'Add Discount Group', exact: true }).click()
      const discount = page.getByRole('region', { name: 'New Discount Group' })
      await discount.getByLabel('Discount preset').selectOption(authority)
      await discount.getByRole('button', { name: 'Load preset' }).click()
      await expect(discount.getByLabel('Discount category')).toHaveValue(category)
      await expect(discount.getByLabel('Rate % or fixed amount')).toHaveValue('20')
      await expect(discount.getByLabel('Tax treatment')).toHaveValue('VATExempt')
      await expect(discount.getByLabel('Regulatory template')).toHaveValue(authority)
      await expect(discount.getByLabel('Active record')).not.toBeChecked()
      await expect(discount.getByLabel('Authorize this verified rule for the company')).not.toBeChecked()
      await discount.getByText('Other Philippine discount references', { exact: true }).click()
      await expect(discount.getByText(/basic necessities and prime commodities · 5% · Reference only/)).toBeVisible()
      await expect(discount.getByText(/Solo parent · 10% · Reference only/)).toBeVisible()
      await save()
      await expect(page.getByRole('row', { name: new RegExp(authority + '.*Inactive') })).toBeVisible()
    }

    await page.getByRole('button', { name: 'Add Discount Group', exact: true }).click()
    const promotion = page.getByRole('region', { name: 'New Discount Group' })
    await promotion.getByLabel('Discount preset').selectOption('commercial-5')
    await promotion.getByRole('button', { name: 'Load preset' }).click()
    await expect(promotion.getByLabel('Rate % or fixed amount')).toHaveValue('5')
    await expect(promotion.getByLabel('Tax treatment')).toHaveValue('ReduceBase')
    await save()

    await page.getByLabel('Master data area').selectOption('withholding-reference')
    await expect(page.getByRole('heading', { name: 'Withholding Tax', exact: true })).toBeVisible()
    await expect(page.getByText(/Creditable withholding tax · 1% on qualifying purchases of goods/)).toBeVisible()
    await expect(page.getByRole('link', { name: 'EWT', exact: true })).toBeVisible()
    await page.getByLabel('Master data area').selectOption('calculator')
    await chooseSearchOption(page, 'Item for line 1', { label: 'SERVICE-01 · Synthetic Invoice Service' })
    await page.getByRole('button', { name: 'Resolve item price' }).click()
    await expect(page.getByText(/125\.5 per unit/)).toBeVisible()
    await page.getByRole('button', { name: 'Calculate preview' }).click()
    await expect(page.getByRole('heading', { name: 'Calculated totals' })).toBeVisible()
    await expect(page.getByRole('row', { name: /Synthetic Invoice Service.*15\.06.*140\.56/ })).toBeVisible()
    expect(await page.evaluate(() => [sessionStorage.length, localStorage.length])).toEqual([0, 0])
    await capture(page, info.project.name + '-master-calculation')
    expect(faults).toEqual([])
  })

  test('Phase 9 recovers historical coverage, accounting references and marketplace issuance', async ({ page, browser }, info) => {
    test.setTimeout(150_000)
    const faults: string[] = []
    page.on('pageerror', error => faults.push(error.message))
    page.on('response', response => { if (response.status() >= 500) faults.push(response.url() + ': ' + response.status()) })
    await register(page, 'phase9-' + suffix() + '@example.test', randomUUID(), 'b2b')
    await page.getByRole('button', { name: 'Continue to checkout' }).click()
    await page.getByRole('button', { name: 'Simulate successful payment' }).click()
    await page.getByRole('link', { name: 'Open client workspace' }).click()
    await createCompany(page, 'RECON9', 'Synthetic Reconciliation Company')
    async function read(path: string) {
      const response = await page.request.get(path)
      expect(response.ok(), await response.text()).toBeTruthy()
      return response.json()
    }
    const { subscriberId, companyId, branchId } = (await read('/api/workspace')).active
    const company = '/api/workspace/' + subscriberId + '/companies/' + companyId
    const wallet = '/api/billing/subscribers/' + subscriberId + '/summary'
    const before = (await read(wallet)).wallet.available
    const token = (await read('/api/auth/csrf')).token
    async function mutate(path: string, data: object, method = 'POST') {
      const response = await page.request.fetch(path, { data, method, headers: { 'X-EFiscal-CSRF': token } })
      expect(response.ok(), await response.text()).toBeTruthy()
      return response.status() === 204 ? null : response.json()
    }
    const master = company + '/master-data/'
    const add = async (kind: string, code: string, data: object) => (await mutate(master + kind, { code, name: code, active: true, data })).id
    const unit = await add('units', 'EA', { symbol: 'ea' })
    const taxGroup = await add('tax-groups', 'VAT', { classification: 'VATable', treatment: 'Exclusive', rounding: 'HalfAway',
      effectiveFrom: '2026-01-01', companyAuthorized: true, authority: 'PH-NIRC-STANDARD-VAT',
      components: [{ kind: 'VAT', basis: 'NetSales', rate: '12' }] })
    const item = await add('items', 'SERVICE', { itemType: 'Services', unit, price: '100', taxGroup })
    const shippingItemId = await add('items', 'SHIPPING', { itemType: 'Services', unit, price: '25', taxGroup })
    const sellerDiscountGroupId = await add('discount-groups', 'SELLER5', { category: 'Commercial', method: 'Fixed', amount: '5', scope: 'Line',
      priority: '10', combination: 'Stackable', taxTreatment: 'ReduceBase', effectiveFrom: '2026-01-01' })
    const customer = await add('customers', 'BUYER', { classification: 'Corporate', registeredName: 'Synthetic buyer', email: 'buyer@example.test' })
    await mutate(company + '/configuration/sender', { expectedRevision: 0, profile: {
      senderName: 'Synthetic Seller', senderEmail: 'seller@example.test', provider: 'platform', cc: [], bcc: [],
    } }, 'PUT')

    const connect = company + '/connect'
    const reconciliation = connect + '/reconciliation'
    async function bind(code: string, resourceId: string, mapping = {}) {
      await approveMarketplaceIntegration(page, code)
      const auth = await mutate(connect + '/catalog/' + code + '/authorize', {})
      const link = await mutate(connect + '/connections', { versionId: auth.versionId, proof: auth.proof, resourceId, name: resourceId, branchId })
      const endpoint = connect + '/connections/' + link.id
      await mutate(endpoint + '/test', { scenario: 'success' })
      await mutate(endpoint + '/mapping', { customerId: customer, itemId: item, unitId: unit, expectedVersion: 0, ...mapping }, 'PUT')
      await mutate(endpoint + '/activate', {})
      return { id: link.id, endpoint }
    }
    const previous = await bind('development-accounting', 'sample-company-mnl')
    const current = await bind('development-accounting', 'sample-company-ceb')
    const store = await bind('development-commerce', 'sample-store-mnl', { shippingItemId, sellerDiscountGroupId })
    await mutate(current.endpoint + '/references', { kind: 'Item', localKey: shippingItemId, externalId: 'DEMO-SHIPPING' }, 'PUT')
    const defaults = (await read(connect + '/mapping-fields/Outbound')).defaults
    async function outbound(connectionId: string, documentType: string) {
      const path = connect + '/mapping-profiles'
      const profile = await mutate(path, { connectionId, documentType, name: documentType + ' fixture', direction: 'Outbound' })
      const rules = defaults.map((rule: { target: string; operation: string }) =>
        rule.target === 'item' ? { ...rule, operation: 'reference' } : rule)
      await mutate(path + '/' + profile.id + '/versions', { rules, expectedVersion: 0 })
      await mutate(path + '/' + profile.id + '/activate', { version: 1 })
      return profile.id
    }
    const prevMapping = await outbound(previous.id, 'SalesInvoice')
    const currentMapping = await outbound(current.id, 'SalesInvoice')
    const creditMapping = await outbound(previous.id, 'CreditMemo')
    const integration = '/portal/client/integrations'
    await page.goto(integration + '/synchronization')
    for (const [profile, start, end] of [[prevMapping, '2026-01-01', '2026-10-31'], [currentMapping, '2026-11-01', '']]) {
      await page.getByLabel('Destination branch').selectOption(branchId)
      await page.getByLabel('Outbound mapping profile').selectOption(profile)
      await page.getByLabel('Destination start date (optional)').fill(start)
      await page.getByLabel('Destination end date (optional)').fill(end)
      await page.getByLabel('Destination change reason').fill('Approved synthetic cutover')
      await page.getByRole('checkbox', { name: 'Approve inclusive destination window' }).check()
      await page.getByRole('button', { name: 'Approve destination window' }).click()
      await expect(page.getByRole('status')).toContainText('Destination window approved')
    }
    await expect(page.getByRole('region', { name: 'Accounting destination history' })).toContainText('2026-10-31')
    await mutate(connect + '/accounting/destinations', { profileId: creditMapping, branchId,
      documentType: 'CreditMemo', enabled: true, automatic: true }, 'PUT')

    const workspace = '/portal/client/reconciliation'
    await page.goto(integration + '/reconciliation-settings')
    await page.getByLabel('Accounting connection', { exact: true }).selectOption(previous.id)
    await page.getByLabel('Intended eFiscal adoption date').fill('2027-01-01')
    await page.getByLabel('Reconciliation end date').fill('2027-01-10')
    await page.getByLabel('Coverage mode').selectOption('FullCoverage')
    await page.getByLabel('Configuration reason').fill('Verify adoption coverage')
    await page.getByRole('button', { name: 'Preview coverage' }).click()
    await expect(page.getByText('No overlap found')).toBeVisible()
    async function activateCoverage(version: number) {
      await page.getByRole('button', { name: 'Save coverage draft' }).click()
      await page.getByRole('checkbox', { name: /I confirm this coverage/ }).check()
      await page.getByRole('button', { name: 'Activate coverage' }).click()
      const versionRow = page.getByRole('region', { name: 'Coverage versions' }).getByRole('row')
        .filter({ has: page.getByRole('cell', { name: 'v' + version, exact: true }) })
      await expect(versionRow.getByRole('cell', { name: 'Active', exact: true })).toBeVisible()
    }
    await activateCoverage(1)
    async function discover() {
      const job = await mutate(reconciliation + '/jobs', { connectionId: previous.id, kind: 'Discovery', from: '2026-01-01',
        through: '2027-02-01', key: randomUUID() })
      await expect.poll(async () => (await read(reconciliation + '/jobs')).items.find((x: { id: string }) => x.id === job.id)?.state, { timeout: 20_000 }).toBe('Completed')
    }
    await discover()
    await page.goto(workspace + '/register')
    await page.getByLabel('Reconciliation status').selectOption('HistoricalExcluded')
    await expect(page.getByText('MOCK-MNL-HIST', { exact: true })).toBeVisible()
    await page.goto(integration + '/reconciliation-settings')
    await page.getByLabel('Accounting connection', { exact: true }).selectOption(previous.id)
    await page.getByLabel('Coverage mode').selectOption('EfiscalOnly')
    await page.getByLabel('Configuration reason').fill('Verify eFiscal-only mode')
    await activateCoverage(2)
    await discover()
    expect((await read(reconciliation + '/overview')).missingEfiscal).toBe(0)

    async function retrieve(type: string, number: string, action: string) {
      await page.goto(workspace + '/references')
      await page.getByLabel('Historical accounting connection').selectOption(previous.id)
      await page.getByLabel('Historical document type').selectOption(type)
      await page.getByRole('button', { name: number, exact: true }).click()
      await page.getByLabel('Retrieval purpose').fill('Authorized synthetic source review')
      await page.getByRole('button', { name: 'Record historical evidence' }).click()
      await page.getByRole('link', { name: action }).click()
    }
    await retrieve('SalesOrder', 'EXT-SO-MNL-1003', 'Open invoice form from historical Sales Order')
    await expect(page.getByText('EXT-SO-MNL-1003', { exact: false }).first()).toBeVisible()
    await expect(page.getByLabel('Quantity for line 1', { exact: true })).toHaveValue('2')
    await retrieve('SalesInvoice', 'MOCK-MNL-HIST', 'Open Credit Memo from historical Sales Invoice')
    await expect(page.getByText(/Remaining eligible quantity 1.5/)).toBeVisible()
    await page.getByLabel('Adjustment reason').fill('Approved historical return')
    await page.getByLabel('Quantity for line 1', { exact: true }).fill('1')

    async function saveDocument() {
      await page.getByLabel('Document date').fill('2026-11-15')
      await page.getByRole('button', { name: 'Calculate totals' }).click()
      await expect(page.getByRole('heading', { name: 'Calculated document totals' })).toBeVisible()
      await page.getByRole('button', { name: 'Save & Send', exact: true }).click()
      await page.getByRole('button', { name: 'Confirm Save & Send' }).click()
      await expect(page).toHaveURL(/\/documents\/(CreditMemo|SalesInvoice)\/[0-9a-f-]{36}$/)
      return page.url().split('/').pop()!
    }
    await saveDocument()
    await mutate(store.endpoint + '/import-orders', {})
    const orders = (await read(connect + '/source-orders')).items
    const key = orders.find((x: { status: string }) => x.status === 'Paid').key
    await page.goto('/portal/client/documents/SalesInvoice/new?externalSource=' + encodeURIComponent(key))
    await expect(page.getByText('Invoice total PHP 582.4 · Marketplace settlement PHP 562.4')).toBeVisible()
    const invoice = await saveDocument()
    expect((await read(wallet)).wallet.available).toBe(before - 2)
    await expect.poll(async () => (await read(connect + '/accounting/jobs/' + invoice)).status, { timeout: 20_000 }).toBe('Synchronized')
    async function check(scenario: string, status: string) {
      await mutate(reconciliation + '/development/' + invoice + '/external-revision', { scenario })
      await mutate(reconciliation + '/jobs', { documentId: invoice, key: randomUUID() })
      await expect.poll(async () => (await read(reconciliation + '/documents/' + invoice)).items[0]?.status, { timeout: 20_000 }).toBe(status)
      return (await read(reconciliation + '/documents/' + invoice)).items[0].id
    }
    const mismatch = await check('Vat', 'TaxMismatch')
    await page.goto(workspace + '/comparison/' + mismatch)
    await expect(page.getByRole('heading', { name: 'Side-by-side comparison' })).toBeVisible()
    await page.getByText('Tax Mismatch · vat · Open', { exact: true }).click()
    await page.getByLabel('Investigation note').fill('Verified variance in independent accounting readback.')
    await page.getByRole('button', { name: 'Save investigation event' }).click()
    await expect(page.getByRole('status')).toContainText('Review event saved')
    await check('Exact', 'Matched')
    await page.reload()
    await expect(page.getByText(/Resolved After Verification/).first()).toBeVisible()
    await page.goto(workspace + '/reports')
    await expect(page.getByRole('link', { name: 'Export CSV' })).toBeVisible()
    expect((await page.request.get(reconciliation + '/reports/xlsx')).ok()).toBeTruthy()
    const outsider = await browser.newContext({ baseURL: info.project.use.baseURL })
    try {
      expect((await outsider.request.get(reconciliation + '/register')).status()).toBe(401)
    } finally { await outsider.close() }
    expect(faults).toEqual([])
    await capture(page, info.project.name + '-phase9-reconciliation')
  })

  test('individual registration and password recovery', async ({ page }, info) => {
    const email = 'individual-' + suffix() + '@example.test'
    await register(page, email, randomUUID(), 'b2c')
    await page.locator('.workspace-account-menu summary').click()
    await page.getByRole('button', { name: 'Sign Out' }).click()
    await expect(page).toHaveURL(/\/sign-in$/)
    await page.getByRole('link', { name: 'Forgot Password' }).click()
    await expect(page).toHaveURL(/\/forgot-password$/)
    await page.locator('#recovery-email').fill(email)
    await page.getByRole('button', { name: 'Send email' }).click()
    await expect(page.getByRole('status')).toContainText('Only registered, verified accounts')
    const message = await emailLink(email, 'Reset your password')
    const link = message.match(/https?:\/\/[^\s]+/)![0]
    expect(new URL(link).pathname).toBe('/forgot-password')
    expect(link).not.toContain(message.match(/[0-9]{8}/)![0])
    const requests: string[] = []
    page.on('request', request => {
      if (request.url().endsWith('/auth/forgot-password')) requests.push(request.method())
    })
    await page.goto(link)
    await expect(page.getByRole('status')).toContainText(email)
    await page.getByRole('button', { name: 'Change email address' }).click()
    await expect(page.getByLabel('Email address')).toBeVisible()
    await page.goto(link)
    await expect(page.getByLabel('Verification code')).toBeVisible()
    expect(requests).toHaveLength(0)
    await expect(page.getByLabel('New password', { exact: true })).toHaveCount(0)
    await page.getByLabel('Verification code').fill(message.match(/[0-9]{8}/)![0])
    await page.getByRole('button', { name: 'Verify code' }).click()
    const password = randomUUID()
    await page.getByLabel('New password', { exact: true }).fill(password)
    await page.getByLabel('Confirm new password').fill(password)
    await page.getByRole('button', { name: 'Reset password' }).click()
    await expect(page.getByRole('heading', { name: 'Password reset', exact: true })).toBeVisible()
    await signIn(page, email, password)
    await expect(page.getByText('Pending Payment', { exact: true })).toBeVisible()
    if (info.project.name === 'desktop') {
      await page.locator('.workspace-account-menu summary').click()
      await page.getByRole('button', { name: 'Sign Out' }).click()
      await expect(page).toHaveURL(/\/sign-in$/)
      await capture(page, 'desktop-client-sign-in')
    }
  })
})
