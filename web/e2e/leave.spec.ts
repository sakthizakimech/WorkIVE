import { expect, test, type Page } from '@playwright/test'
import { approveMatching, signIn, signOut } from './helpers'

/** A Tuesday-Wednesday pair a few months ahead, varied per run so reruns on one database don't overlap. */
function futureWeekdays() {
  const now = new Date()
  const monthsAhead = 2 + (Math.floor(Date.now() / 60_000) % 8)
  const d = new Date(now.getFullYear(), now.getMonth() + monthsAhead, 8 + (Math.floor(Date.now() / 1000) % 3) * 7)
  while (d.getDay() !== 2) d.setDate(d.getDate() + 1)
  return { monthsAhead, start: d.getDate(), end: d.getDate() + 1 }
}

async function pickRange(page: Page, monthsAhead: number, start: number, end: number) {
  await page.locator('#apply-leave .p-datepicker input').click()
  const panel = page.locator('.p-datepicker-panel')
  for (let i = 0; i < monthsAhead; i++) await panel.locator('.p-datepicker-next-button').click()
  const day = (n: number) => panel.locator('td:not(.p-datepicker-other-month) > span', { hasText: new RegExp(`^${n}$`) }).first()
  await day(start).click()
  await day(end).click()
  await page.keyboard.press('Escape')
}

test('an employee applies for leave and it is approved', async ({ page }) => {
  test.setTimeout(180_000)
  const { monthsAhead, start, end } = futureWeekdays()

  await signIn(page, 'demo', 'employee@demo-hcm.example')
  await page.goto('/me/leave')
  await page.getByRole('button', { name: 'Apply for leave' }).click()
  await page.locator('#apply-leave .p-select').first().click()
  // Unpaid leave has no balance, so the test works for any future dates.
  await page.locator('.p-select-option', { hasText: /Unpaid/ }).first().click()
  await pickRange(page, monthsAhead, start, end)
  await expect(page.getByText(/2 day\(s\) requested/)).toBeVisible()
  const created = page.waitForResponse(r => r.url().endsWith('/api/v1/leave/requests') && r.request().method() === 'POST')
  await page.getByRole('button', { name: 'Submit' }).click()
  expect((await created).status()).toBeLessThan(300)
  await signOut(page)

  // Approve at every step of the chain (manager, then HR when the workflow has a second step).
  for (const approver of ['manager', 'hr', 'admin']) {
    await signIn(page, 'demo', `${approver}@demo-hcm.example`)
    await approveMatching(page, /John Mathews/)
    await signOut(page)
  }

  await signIn(page, 'demo', 'employee@demo-hcm.example')
  await page.goto('/me/leave')
  await expect(page.locator('tr').filter({ hasText: 'Approved' }).first()).toBeVisible()
})
