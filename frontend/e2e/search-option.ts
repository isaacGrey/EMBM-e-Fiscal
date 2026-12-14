import type { Locator, Page } from '@playwright/test'

export async function chooseSearchOption(page: Page | Locator, field: string, choice: string | { label: string }) {
  const trigger = page.getByRole('button', { name: field, exact: true })
  await trigger.click()
  const list = page.getByRole('listbox', { name: field + ' results', exact: true })
  if (typeof choice === 'object') await list.getByRole('option', { name: choice.label, exact: true }).click()
  else await list.locator('[data-option-value=' + JSON.stringify(choice) + ']').click()
}
