import { expect, type Page } from '@playwright/test'

export const PASSWORD = process.env.E2E_PASSWORD ?? 'Demo@Workive2026'

/** Signs in through the login form and waits for the app shell. */
export async function signIn(page: Page, organization: string, email: string, password = PASSWORD) {
  await page.goto('/login')
  await page.locator('#tenant').fill(organization)
  await page.locator('#email').fill(email)
  await page.locator('#password').fill(password)
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
  await expect(page).not.toHaveURL(/\/login/)
  await expect(page.locator('main')).toBeVisible()
}

export async function signOut(page: Page) {
  await page.context().clearCookies()
  await page.evaluate(() => localStorage.clear())
}

/** Collects failed API calls (5xx and tenant errors) and uncaught page errors while a test runs. */
export function watchErrors(page: Page) {
  const errors: string[] = []
  page.on('pageerror', e => errors.push(`page error: ${e.message}`))
  page.on('response', async r => {
    if (!r.url().includes('/api/')) return
    if (r.status() >= 500) errors.push(`${r.status()} ${r.request().method()} ${r.url()}`)
    else if (r.status() === 400) {
      const body = await r.text().catch(() => '')
      if (body.includes('tenant_required')) errors.push(`tenant_required ${r.url()}`)
    }
  })
  return errors
}

/** Opens the approvals inbox and approves every item whose title matches. Returns how many were approved. */
export async function approveMatching(page: Page, title: RegExp) {
  await page.goto('/approvals')
  await page.waitForLoadState('networkidle')
  let approved = 0
  for (let i = 0; i < 10; i++) {
    const item = page.getByText(title).first()
    if (!(await item.count())) break
    await item.click()
    const dialog = page.getByRole('dialog')
    const done = page.waitForResponse(r => /\/workflow\/.*(approve|decision|act)/i.test(r.url()) && r.request().method() === 'POST')
    await dialog.getByRole('button', { name: 'Approve', exact: true }).click()
    expect((await done).status()).toBeLessThan(300)
    await expect(dialog).toBeHidden()
    approved++
    await page.reload()
    await page.waitForLoadState('networkidle')
  }
  return approved
}
