import { mkdir } from 'node:fs/promises'
import { join } from 'node:path'
import { expect, test } from '@playwright/test'

test('homepage renders, and section navigation and FAQs work', async ({ page }, testInfo) => {
  const faults: string[] = []
  page.on('pageerror', error => faults.push(error.message))
  page.on('console', message => {
    if (message.type() === 'error' || message.type() === 'warning') faults.push(message.text())
  })
  page.on('requestfailed', request => faults.push(request.url() + ' ' + request.failure()?.errorText))
  page.on('response', response => {
    if (response.status() >= 400) faults.push(response.status() + ' ' + response.url())
  })

  const devTools = await page.context().newCDPSession(page)
  await devTools.send('Performance.enable')
  await devTools.send('Log.enable')
  devTools.on('Log.entryAdded', ({ entry }) => {
    if (entry.level === 'error' || entry.level === 'warning') faults.push(entry.text)
  })

  await page.goto('/')
  await expect(page.getByRole('heading', { name: 'Electronic Invoicing, Built for the Philippines.' })).toBeVisible()
  await expect(page.getByText('Sample data', { exact: true })).toHaveCount(0)
  await page.evaluate(() => document.fonts.ready.then(() => undefined))
  await expect(page.locator('.hero').getByRole('link', { name: 'Request a connection' })).toBeVisible()
  const workspace = page.getByRole('region', { name: 'eFiscal on desktop and mobile' })
  for (const device of ['desktop', 'mobile']) {
    const image = workspace.getByRole('link', { name: `Open full-size ${device} screenshot in a new tab` }).getByRole('img')
    await expect(image).toBeVisible()
    await expect.poll(() => image.evaluate(element => (element as HTMLImageElement).naturalWidth)).toBeGreaterThan(0)
  }
  const metrics = Object.fromEntries((await devTools.send('Performance.getMetrics')).metrics.map(metric => [metric.name, metric.value]))
  console.log(testInfo.project.name, 'browser script duration (s):', metrics.ScriptDuration, 'layout duration (s):', metrics.LayoutDuration)

  const viewportWidth = page.viewportSize()!.width
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(viewportWidth)
  const screenshots = process.env.EFISCAL_SCREENSHOTS
  if (screenshots) {
    await mkdir(screenshots, { recursive: true })
    const name = testInfo.project.name
    await page.screenshot({ path: join(screenshots, name + '.png'), animations: 'disabled' })
    await page.screenshot({ path: join(screenshots, name + '-full.png'), fullPage: true, animations: 'disabled' })
  }

  await page.getByRole('link', { name: 'Explore e-Invoicing' }).click()
  await expect(page).toHaveURL(/#product$/)
  const toggle = page.getByRole('button', { name: 'Open navigation' })
  const compact = await toggle.isVisible()
  if (compact) await toggle.click()
  const nav = page.getByRole('navigation', { name: compact ? 'Mobile navigation' : 'Primary', exact: true })
  await nav.getByRole('link', { name: 'How It Works' }).click()
  await expect(page).toHaveURL(/\/how-it-works$/)
  if (compact) await expect(nav).toBeHidden()
  await page.goBack()
  await expect(page).toHaveURL(/#product$/)

  await page.getByText('Can I edit an invoice after Save & Send?', { exact: true }).click()
  await expect(page.getByText('Committed electronic invoices are permanent.', { exact: false })).toBeVisible()
  await page.getByText('Does a Sales Order count as an electronic invoice?', { exact: true }).click()
  await expect(page.getByText('Save commits the order with zero credit use.', { exact: false })).toBeVisible()
  await expect(page.locator('#product').getByRole('heading', { level: 3 })).toHaveText([
    'Electronic Invoicing', 'Philippine Tax Configuration', 'Accounting Integration',
    'Electronic Invoice Reconciliation', 'BIR Reporting Readiness', 'Secure Invoice Records',
  ])
  await expect(page.locator('#integrations .integration-card')).toHaveCount(10)
  await expect(page.locator('#integrations').getByText('Tested in pilot', { exact: true })).toHaveCount(3)
  await expect(page.locator('#compliance').getByText('Live BIR transmission is disabled pending formal authorization.')).toBeVisible()
  expect(faults).toEqual([])
})

test('connection request and client sign-in are reachable', async ({ page }) => {
  await page.goto('/')
  await page.locator('.hero').getByRole('link', { name: 'Request a connection' }).click()
  await expect(page.getByRole('heading', { name: 'Request a connection' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Submit connection request' })).toBeVisible()
  const connection = page.getByLabel('Connection type')
  await expect(connection.getByRole('option', { name: 'E-commerce · Coming soon' })).toBeDisabled()
  await connection.selectOption('Other accounting software')
  await expect(connection).toHaveValue('Other accounting software')
  await connection.selectOption('Standalone eFiscal')
  await expect(connection).toHaveValue('Standalone eFiscal')
  await connection.selectOption('AccountingSuite / 1C')
  await expect(connection).toHaveValue('AccountingSuite / 1C')
  await expect(page.getByLabel('Registered business name')).toHaveAttribute('placeholder', 'Business name as registered')
  const classification = page.getByRole('combobox', { name: 'Business classification', exact: true })
  await classification.selectOption('Other')
  await expect(page.getByLabel('Specify business classification')).toBeVisible()
  await classification.selectOption('Corporation')
  await expect(page.getByLabel('Specify business classification')).toHaveCount(0)
  await page.goto('/how-it-works')
  await page.getByRole('link', { name: 'Sign in to your workspace' }).click()
  await expect(page).toHaveURL(/\/sign-in$/)
  await page.goto('/preview/client')
  await expect(page).toHaveURL(/\/sign-in$/)
  await expect(page.getByRole('heading', { name: 'Client Business Portal' })).toBeVisible()
  await expect(page.getByLabel(/RDO/)).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Sign In' })).toBeEnabled()
  await page.getByRole('link', { name: 'Forgot Password' }).click()
  await expect(page.getByRole('heading', { name: 'Forgot Password' })).toBeVisible()
})

test('privileged portals expose no records and government sign-in remains gated', async ({ page }) => {
  await page.goto('/portal/admin')
  await expect(page.getByRole('table')).toHaveCount(0)
  await page.getByRole('link', { name: 'Sign In', exact: true }).click()
  await expect(page).toHaveURL(/\/admin\/sign-in$/)
  await expect(page.getByRole('heading', { name: 'Super Admin Portal' })).toBeVisible()
  await expect(page.getByLabel('Authenticator code')).toBeVisible()
  await expect(page.getByLabel(/RDO/)).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Sign In' })).toBeEnabled()

  await expect(page.getByLabel('Administrator email')).toBeVisible()
  await page.goto('/vendor/sign-in')
  await expect(page.getByRole('heading', { name: 'Page not found' })).toBeVisible()

  await page.goto('/portal/bir')
  await expect(page.getByRole('heading', { name: 'Access unavailable' })).toBeVisible()
  await page.getByRole('link', { name: 'Sign In' }).click()
  const localFixture = process.env.EFISCAL_LOCAL_BIR === '1'
  await expect(page.getByLabel(localFixture ? 'Synthetic regulator email' : 'Authorized government email or user ID')).toBeVisible()
  const rdo = page.getByLabel('Revenue District Office (RDO)')
  if (localFixture) {
    await expect(rdo).toBeEnabled()
    await expect(rdo).toHaveAttribute('required', '')
    await expect(page.getByRole('button', { name: 'Sign In' })).toBeEnabled()
  } else {
    await expect(rdo).toBeDisabled()
    await expect(page.getByRole('button', { name: 'Sign In' })).toBeDisabled()
  }
  await expect(page.getByText('An RDO request never grants access.', { exact: false })).toBeVisible()
})
