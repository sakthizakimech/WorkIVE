import { expect, test, type Page } from '@playwright/test'
import { approveMatching, signIn, signOut } from './helpers'

const button = (page: Page, name: string | RegExp) => page.getByRole('button', { name, exact: typeof name === 'string' })

/** The current stage, read from the action buttons the run page offers. */
async function stage(page: Page) {
  const checks: [string, string | RegExp][] = [['locked', 'Publish'], ['approved', 'Lock'], ['review', 'Reopen'], ['draft', /^(Calculate|Recalculate)$/]]
  await expect(button(page, /^(Calculate|Recalculate|Reopen|Lock|Publish|Export)$/).first()).toBeVisible()
  for (const [s, name] of checks) if (await button(page, name).isVisible()) return s
  return 'published'
}

async function openRun(page: Page) {
  await page.goto('/payroll/runs')
  await page.waitForLoadState('networkidle')
  await button(page, 'New run').click()
  const dialog = page.getByRole('dialog')
  const entity = dialog.locator('.p-select').first()
  if (await entity.locator('.p-placeholder').count()) {
    await entity.click()
    await page.locator('.p-select-option').first().click()
  }
  const created = page.waitForResponse(r => r.url().endsWith('/api/v1/payroll/runs') && r.request().method() === 'POST')
  await dialog.getByRole('button', { name: 'Create' }).click()
  if (!(await created).ok()) {
    // Reruns on the same database: this month's run exists already.
    await page.keyboard.press('Escape')
    await page.locator('tbody tr').first().click()
  }
  await expect(page).toHaveURL(/\/payroll\/runs\/[0-9a-f-]{36}/)
  return page.url()
}

async function confirm(page: Page, name: string | RegExp) {
  await page.getByRole('dialog').or(page.getByRole('alertdialog')).getByRole('button', { name }).last().click()
}

test('payroll runs a month end to end and the employee sees the payslip', async ({ page }) => {
  test.setTimeout(300_000)
  await signIn(page, 'demo', 'payroll@demo-hcm.example')
  const url = await openRun(page)

  if (await stage(page) === 'draft') {
    await button(page, /^(Calculate|Recalculate)$/).click()
    await expect(button(page, 'Submit for approval')).toBeVisible({ timeout: 120_000 })
    await expect(page.locator('tbody tr').first()).toBeVisible()
    await button(page, 'Submit for approval').click()
    await confirm(page, 'Submit')
    await expect(button(page, 'Reopen')).toBeVisible()
  }

  if (await stage(page) === 'review') {
    await signOut(page)
    for (const approver of ['finance', 'admin', 'ceo']) {
      await signIn(page, 'demo', `${approver}@demo-hcm.example`)
      await approveMatching(page, /^Payroll .* \d{4}-\d{2}$/)
      await signOut(page)
    }
    await signIn(page, 'demo', 'payroll@demo-hcm.example')
    await page.goto(url)
  }

  if (await stage(page) === 'approved') {
    await button(page, 'Lock').click()
    await confirm(page, /Lock|Confirm|Yes/)
    await expect(button(page, 'Publish')).toBeVisible()
  }
  if (await stage(page) === 'locked') {
    await button(page, 'Publish').click()
    await confirm(page, /Publish|Confirm|Yes/)
    await expect(button(page, 'Publish')).toBeHidden()
  }
  expect(await stage(page)).toBe('published')

  await signOut(page)
  await signIn(page, 'demo', 'employee@demo-hcm.example')
  await page.goto('/me/payslips')
  const month = new Date().toLocaleString('en-GB', { month: 'long' })
  await expect(page.getByText(new RegExp(month)).first()).toBeVisible()
})
