import { randomUUID } from 'node:crypto'
import { expect, test } from '@playwright/test'

test('client request reaches vendor onboarding and the owner can allocate credits', async ({ page, request }) => {
  const vendorEmail = process.env.EFISCAL_PHASE7_VENDOR_EMAIL
  const vendorPassword = process.env.EFISCAL_PHASE7_VENDOR_PASSWORD
  test.skip(!vendorEmail || !vendorPassword, 'Configure the local vendor onboarding and credit management fixture.')
  const catalog = await (await request.get('/api/billing/catalog')).json()
  test.skip(catalog.checkoutAvailable, 'Use the default manual onboarding mode.')
  const id = randomUUID().slice(0, 8)
  const company = 'Synthetic Intake ' + id
  const email = 'intake-' + id + '@example.test'
  const failures: string[] = []
  page.on('pageerror', error => failures.push(error.message))
  page.on('response', response => {
    if (response.status() >= 500) failures.push(String(response.status()) + ' ' + response.url())
  })

  await page.goto('/pricing')
  await expect(page).toHaveURL(/\/request-connection$/)
  await page.getByLabel('Company name').fill(company)
  await page.getByLabel('Contact name').fill('Synthetic Contact')
  await page.getByLabel('Business email').fill(email)
  await page.getByLabel('Contact number').fill('09000000000')
  await page.getByLabel('Connection type').selectOption('AccountingSuite / 1C')
  await page.getByRole('checkbox', { name: /I agree/ }).check()
  await page.getByRole('button', { name: 'Submit connection request' }).click()
  await expect(page.getByRole('heading', { name: 'Request received' })).toBeVisible()

  await page.goto('/vendor/sign-in')
  await page.getByLabel('Administrator email').fill(vendorEmail!)
  await page.getByLabel('Password', { exact: true }).fill(vendorPassword!)
  await page.getByRole('button', { name: 'Sign In', exact: true }).click()
  const navigation = page.getByRole('navigation', { name: 'Vendor workspaces' })
  await navigation.getByRole('link', { name: 'Connection Requests', exact: true }).click()
  const inquiry = page.locator('.workspace-card').filter({ has: page.getByRole('heading', { name: company, exact: true }) })
  await expect(inquiry.getByRole('link', { name: 'Reply by email' })).toHaveAttribute('href', new RegExp('^mailto:' + email))
  await inquiry.getByRole('button', { name: 'Mark contacted' }).click()
  await inquiry.getByRole('button', { name: 'Approve company setup' }).click()
  await inquiry.getByRole('link', { name: 'Create company file' }).click()

  await expect(page.getByLabel('Registered Business Name')).toHaveValue(company)
  await expect(page.getByLabel('Business Email')).toHaveValue(email)
  await page.getByLabel('Company File Code').fill('M-' + id.toUpperCase())
  await page.getByLabel('Business Classification').fill('Corporation')
  await page.getByLabel('Registered Address').fill('Synthetic development address')
  await page.getByRole('button', { name: 'Continue' }).click()
  await page.getByLabel('Registered TIN').fill('000000000')
  await page.getByLabel('VAT Registration Status').selectOption('VAT')
  await page.getByLabel('Registered RDO', { exact: true }).selectOption('001')
  await page.getByRole('button', { name: 'Continue' }).click()
  await page.getByLabel('Branch Code').fill('HQ')
  await page.getByLabel('Registered Branch Name').fill('Synthetic Head Office')
  await page.getByLabel('Branch Address').fill('Synthetic development address')
  await page.getByRole('button', { name: 'Continue' }).click()
  await page.getByRole('button', { name: 'Continue' }).click()
  await page.getByRole('button', { name: 'Complete Company Setup' }).click()
  await expect(page.getByText('Company file created. ' + company, { exact: true })).toBeVisible()
  await expect(page.getByLabel('Account owner email')).toHaveValue(email)
  await page.getByRole('button', { name: 'Send setup invitation' }).click()
  await expect(page.getByText('Setup invitation created.', { exact: true })).toBeVisible()

  await page.getByRole('link', { name: 'Allocate client credits' }).click()
  const wallet = page.getByRole('row').filter({ hasText: company })
  await expect(wallet.getByRole('cell').nth(1)).toHaveText('0')
  await page.getByLabel('Additional credits').fill('25')
  await page.getByLabel('Approval reference').fill('MANUAL-' + id)
  await page.getByLabel('Reason').fill('Synthetic credit allocation')
  await page.getByRole('button', { name: 'Record adjustment' }).click()
  await expect(wallet.getByRole('cell').nth(1)).toHaveText('25')
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(page.viewportSize()!.width)
  expect(failures).toEqual([])
})
