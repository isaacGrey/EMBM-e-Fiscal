import { expect, test } from '@playwright/test'

test('sales navigation, register and entry fit the workspace at each viewport', async ({ page }) => {
  const root = '/portal/client'
  const subscriber = { id: 'tenant', status: 'Active', roleId: 'owner', billing: 'manual' }
  const company = { id: 'company', registeredName: 'Example Company', hasBranches: false }
  const active = { subscriberId: subscriber.id, companyId: company.id, branchId: 'hq' }
  const permissions = ['SalesOrder.View', 'Invoice.View', 'CreditMemo.View', 'MasterData.View', 'Reports.View', 'Company.Manage']
  const branch = { id: active.branchId, code: 'HQ', name: 'Head Office', requireClass: false }
  const base = '/api/workspace/tenant/companies/company'
  const logo = 'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/lN8AAAAASUVORK5CYII='
  const order = { id: 'test-order', type: 'SalesOrder', number: 'SO-000001', date: '2026-11-15',
    customerId: 'example', customerName: 'Example Customer', customerCode: 'EXAMPLE', currency: 'PHP', total: '100', credits: 0 }
  const register = { total: 1, page: 1, pageSize: 25,
    items: [{ document: order, electronicDelivery: 'NotApplicable', accounting: 'AwaitingConnection' }] }
  const documentOptions = { canWrite: true, canCommit: true, canExport: true,
    branches: [branch], currencies: [], cwtChoices: [], templates: [] }
  const fixtures = new Map<string, unknown>([
    ['/api/auth/me', { id: 'user', kind: 'Customer', fullName: 'Example Operator' }],
    ['/api/auth/csrf', { token: 'synthetic-token' }],
    ['/api/billing/catalog', { checkoutAvailable: false }],
    ['/api/workspace', { subscribers: [subscriber], active }],
    ['/api/workspace/tenant/companies', { companies: [company], permissions }],
    ['/api/workspace/tenant/credits', { available: 500 }],
    [base, { company: { ...company, logo }, configurationStatus: 'Configured', assignments: [] }],
    [base + '/branches', [branch]],
    [base + '/connect/connections', { items: [] }],
    [base + '/activity/navigation', {}],
    [base + '/reports/dashboard', { credits: 500, types: ['SalesOrder'], revenue: [], monthly: [],
      monthlyInvoices: [], customers: [], items: [], totals: [], recent: [] }],
    [base + '/reports/audit', { hasMore: false, items: [
      { id: 1, at: '2026-11-15T10:00:00Z', actor: 'Example Operator', company: company.registeredName, result: 'Succeeded',
        action: 'CompanyEmailSettingsSaved', module: 'Settings', description: 'Saved company email settings',
        changes: [{ field: 'Sender name', previous: 'Old sender', current: 'New sender' }] },
      { id: 2, at: '2026-11-15T11:00:00Z', actor: 'Example Operator', company: company.registeredName, result: 'Succeeded',
        action: 'PasswordChanged', module: 'Account security', description: 'Changed account password', changes: [] },
    ] }],
    ...(['SalesOrder', 'SalesInvoice', 'CreditMemo'].map(type =>
      [base + '/documents/' + type + '/options', documentOptions] as const)),
    [base + '/documents/SalesOrder/register', register],
    [base + '/documents/SalesInvoice/customer-sources', [{ ...order, status: 'Open', remainingAmount: '100', kind: 'Native' }]],
    [base + '/documents/SalesOrder/test-order/source-lines', { document: order, partialFulfillment: false, lines: [] }],
    [base + '/master-data', { definitions: [
      { key: 'units', label: 'Units of Measure', fields: [], effective: false, canWrite: true, canImport: false, canExport: false },
    ], customFields: [], rdos: [], regulatoryReferences: [], recordTypes: [], fiscalChoices: [] }],
    [base + '/master-data/units', { total: 0, items: [], page: 1, pageSize: 25 }],
    [base + '/master-data/customers/lookup', [{ id: 'example', code: 'EXAMPLE', name: 'Example Customer', active: true }]],
  ])
  const registerQueries: URLSearchParams[] = []
  let simulateRegisterError = false
  let sessionActive = true
  let releaseSession!: () => void
  const initialSession = new Promise<void>(resolve => { releaseSession = resolve })
  await page.clock.install()
  await page.route('**/api/**', async route => {
    const url = new URL(route.request().url())
    if (url.pathname === '/api/auth/me') {
      await initialSession
      if (!sessionActive) return route.fulfill({ status: 401, json: {} })
    }
    if (url.pathname === base + '/documents/SalesOrder/register') {
      registerQueries.push(url.searchParams)
      if (simulateRegisterError) return route.fulfill({ status: 503, json: { title: 'HTTP 503 Internal server details' } })
    }
    if (!fixtures.has(url.pathname) && url.pathname.startsWith(base + '/master-data/') && url.pathname.endsWith('/lookup'))
      return route.fulfill({ json: [] })
    await route.fulfill({ status: fixtures.has(url.pathname) ? 200 : 404, json: fixtures.get(url.pathname) ?? {} })
  })
  try {
    await page.goto(root + '/documents')
    const loading = page.locator('.page-loading')
    await expect(loading.getByRole('status')).toContainText('Checking your session')
    await expect(loading.locator('img')).toBeVisible()
    await expect(loading).toHaveCSS('place-items', 'center')
  } finally {
    releaseSession()
  }
  const companyIdentity = page.locator('.portal-header .workspace-company-identity')
  const mobile = page.viewportSize()!.width <= 760
  const desktopNavigation = page.getByRole('navigation', { name: 'Client workspace', exact: true })
  const mobileNavigation = page.getByRole('navigation', { name: 'Mobile workspace', exact: true })
  if (mobile) {
    await expect(companyIdentity.getByText(company.registeredName, { exact: true })).toBeVisible()
    const companyLogo = companyIdentity.locator('img')
    await expect(companyLogo).toBeVisible()
    await expect.poll(() => companyLogo.evaluate(image => (image as HTMLImageElement).naturalWidth)).toBe(1)
    await expect(desktopNavigation).toBeHidden()
    await expect(mobileNavigation.getByRole('link', { name: 'Sales' })).toHaveAttribute('aria-current', 'page')
    await mobileNavigation.getByRole('button', { name: 'More', exact: true }).click()
    const tools = page.getByRole('dialog', { name: 'More tools' })
    await tools.getByRole('button', { name: 'Integrations', exact: true }).click()
    await expect(tools.getByRole('link', { name: 'Integration Marketplace' })).toBeVisible()
    await page.keyboard.press('Escape')
    await expect(tools).toBeHidden()
    await expect(mobileNavigation.getByRole('button', { name: 'More', exact: true })).toBeFocused()
  } else {
    await expect(companyIdentity).toBeHidden()
    await expect(desktopNavigation).toBeVisible()
    await expect(mobileNavigation).toBeHidden()
    const sidebarCompany = page.locator('#client-navigation .workspace-company-name')
    await expect(sidebarCompany.getByText(company.registeredName, { exact: true })).toBeVisible()
    await expect(sidebarCompany.locator('img')).toBeVisible()
  }
  await page.getByRole('link', { name: 'Sales Order', exact: true }).click()
  await expect(page.getByRole('link', { name: 'Export Excel' })).toBeVisible()
  if (mobile) {
    await expect(page.getByRole('table', { name: 'Sales Order transactions' })).toBeHidden()
    await expect(page.getByRole('link', { name: /SO-000001 Example Customer/ })).toHaveAttribute('href', root + '/documents/SalesOrder/test-order')
    await page.getByLabel('Sort by').selectOption('number')
    await page.getByRole('button', { name: 'Ascending' }).click()
    await expect.poll(() => registerQueries.some(query => query.get('sort') === 'number' && query.get('direction') === 'desc')).toBe(true)
  } else {
    await expect(page.getByRole('table', { name: 'Sales Order transactions' })).toBeVisible()
    await expect(page.getByRole('link', { name: 'SO-000001', exact: true })).toBeVisible()
  }
  await page.getByRole('link', { name: 'Add Sales Order' }).click()
  await expect(page.getByRole('heading', { name: 'New Sales Order' })).toBeVisible()
  const quantity = page.locator('#document-line-1-qty')
  await expect(quantity).toBeEditable()
  await quantity.fill('0')
  await expect(page.getByRole('list', { name: 'Line item errors' })).toContainText(/Line 1.*quantity/i)
  await quantity.fill('4.00')
  await expect(quantity).toHaveValue('4.00')
  await expect(page.getByRole('list', { name: 'Line item errors' })).toBeHidden()
  const toggle = page.getByRole('button', { name: 'Memo and accounting dimensions' })
  const memo = page.getByRole('textbox', { name: 'Memo for line 1' })
  if (page.viewportSize()!.width <= 1100) {
    await expect(memo).toBeHidden()
    await toggle.click()
    await memo.fill('Packing instructions')
    await toggle.click()
    await expect(memo).toBeHidden()
    await toggle.click()
    await expect(memo).toHaveValue('Packing instructions')
  } else {
    await expect(toggle).toBeHidden()
    await expect(memo).toBeVisible()
  }
  await expect(page.getByRole('button', { name: 'Save', exact: true })).toBeVisible()
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(page.viewportSize()!.width)
  if (mobile) await expect(mobileNavigation).toBeHidden()
  sessionActive = false
  await page.clock.fastForward(31_000)
  await expect(page).toHaveURL(/\/sign-in$/)
  await expect(page.getByRole('heading', { name: 'Client Business Portal' })).toBeVisible()
  await expect(page.getByRole('checkbox', { name: 'Remember Me' })).not.toBeChecked()

  sessionActive = true
  await page.reload()
  await expect(page).toHaveURL(/\/portal\/client$/)
  await expect(page.getByRole('heading', { name: 'Dashboard', exact: true })).toBeVisible()

  const chartChooser = page.getByText('Choose dashboard charts', { exact: true })
  await chartChooser.click()
  const netSales = page.getByRole('checkbox', { name: 'Net sales after credit memos' })
  const chart = page.getByRole('heading', { name: 'Monthly net sales', exact: true })
  await expect(chart).toBeVisible()
  expect((await chartChooser.boundingBox())!.y).toBeLessThan((await chart.boundingBox())!.y)
  await netSales.uncheck()
  await expect(chart).toHaveCount(0)
  await page.reload()
  await chartChooser.click()
  await expect(netSales).not.toBeChecked()
  await expect(chart).toHaveCount(0)

  await page.goto(root + '/reports/audit')
  await page.getByRole('button', { name: 'View changes (1)', exact: true }).click()
  const event = page.getByRole('dialog', { name: 'Audit event details' })
  await expect(event.getByRole('row', { name: 'Sender name Old sender New sender' })).toBeVisible()
  await event.getByRole('button', { name: 'Close', exact: true }).click()
  await page.getByRole('row', { name: /Changed account password/ }).getByRole('button', { name: 'View details' }).click()
  await expect(event.getByText(/Password values are never recorded/)).toBeVisible()
  await expect(event.getByRole('region', { name: 'Changed fields' })).toHaveCount(0)

  for (const [type, label] of [['SalesInvoice', 'Sales Invoice'], ['CreditMemo', 'Credit Memo']]) {
    await page.goto(root + '/documents/' + type + '/new')
    await expect(page.getByRole('heading', { name: 'New ' + label })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Save & Send', exact: true })).toBeDisabled()
    await page.getByRole('button', { name: 'Document branch', exact: true }).click()
    const branchSearch = page.getByRole('combobox', { name: 'Find document branch' })
    await expect(branchSearch).toBeFocused()
    await branchSearch.fill('Head Office')
    await page.getByRole('option', { name: /Head Office/ }).click()
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(page.viewportSize()!.width)
    if (type === 'SalesInvoice') {
      await page.getByRole('button', { name: 'Customer', exact: true }).click()
      await page.getByRole('option', { name: /Example Customer/ }).click()
      const picker = page.getByRole('dialog', { name: 'Select a Sales Order' })
      await expect(picker).toBeVisible()
      await picker.getByRole('button', { name: /SO-000001/ }).click()
      await expect(page.getByText(/Sales Order ref/)).toContainText('SO-000001')
    }
  }

  await page.goto(root + '/master-data/units')
  const addRecord = page.getByRole('button', { name: /^Add Unit/ })
  await addRecord.click()
  const editor = page.getByRole('dialog', { name: /^New Unit/ })
  await expect(editor.getByRole('textbox', { name: 'Code', exact: true })).toBeEditable()
  await editor.getByRole('textbox', { name: 'Code', exact: true }).fill('BOX')
  await editor.getByRole('button', { name: 'Close', exact: true }).click()
  await expect(editor).toBeHidden()
  await expect(addRecord).toBeFocused()

  simulateRegisterError = true
  await page.goto(root + '/documents/SalesOrder')
  await expect(page.getByRole('alert')).toHaveText('eFiscal could not complete this request. Try again in a moment.')
  await expect(page.getByText(/Internal server details|HTTP 503/)).toHaveCount(0)
})
