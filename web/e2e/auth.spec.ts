import { expect, test } from '@playwright/test'
import { PASSWORD, signIn, watchErrors } from './helpers'

const roles = ['admin', 'hr', 'finance', 'payroll', 'it', 'manager', 'employee', 'ceo']

for (const role of roles) {
  test(`${role} signs in to the demo organization`, async ({ page }) => {
    const errors = watchErrors(page)
    await signIn(page, 'demo', `${role}@demo-hcm.example`)
    await page.waitForLoadState('networkidle')
    expect(errors).toEqual([])
  })
}

test('a wrong password is refused with a message', async ({ page }) => {
  await page.goto('/login')
  await page.locator('#tenant').fill('demo')
  await page.locator('#email').fill('employee@demo-hcm.example')
  await page.locator('#password').fill(PASSWORD + 'x')
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
  await expect(page.locator('.p-message-error')).toBeVisible()
  await expect(page).toHaveURL(/\/login/)
})

test('an MNC country HR user signs in', async ({ page }) => {
  await signIn(page, 'mnc', 'sa.hr@mnc-hcm.example')
  await expect(page.getByText('Meridian Global Group').first()).toBeAttached()
})

test('the platform administrator lands on the platform pages', async ({ page }) => {
  test.skip(!process.env.E2E_PLATFORM_PASSWORD, 'E2E_PLATFORM_PASSWORD not set')
  const errors = watchErrors(page)
  await signIn(page, '', process.env.E2E_PLATFORM_EMAIL ?? 'platform@workive.local', process.env.E2E_PLATFORM_PASSWORD)
  await expect(page).toHaveURL(/\/platform\/tenants/)
  await page.waitForLoadState('networkidle')
  expect(errors).toEqual([])
})

test('a user switches to another organization from the profile menu', async ({ page }) => {
  await signIn(page, 'demo', 'employee@demo-hcm.example')
  await page.locator('header button[aria-haspopup="true"]').last().click()
  await page.getByRole('menuitem', { name: 'Switch organization' }).click()
  await expect(page).toHaveURL(/\/login\?switch=1/)
  await expect(page.locator('#tenant')).toHaveValue('')
  await expect(page.locator('#email')).toHaveValue('employee@demo-hcm.example')
  // The old session is closed: opening the app asks for a sign-in again.
  await page.goto('/')
  await expect(page).toHaveURL(/\/login/)
  await signIn(page, 'mnc', 'admin@mnc-hcm.example')
  await expect(page.getByText('Meridian Global Group').first()).toBeAttached()
})
