import { expect, test, type Page } from '@playwright/test'
import { signIn } from './helpers'

/** Every configuration screen opens an existing record from its list and saves it. Screens the demo leaves empty get a record first. */
const SCREENS: [path: string, tab?: string][] = [
  ['/organization', 'Branches'], ['/organization', 'Departments'], ['/organization', 'Teams'], ['/organization', 'Cost centers'], ['/organization', 'Grades'],
  ['/organization', 'Positions'], ['/organization', 'Dimensions'], ['/organization', 'Dimension values'], ['/organization', 'Regions'],
  ['/leave/types', 'Leave types'], ['/attendance/shifts', 'Shifts'], ['/attendance/shifts', 'Overtime rules'], ['/attendance/roster-setup', 'Duty posts'],
  ['/attendance/roster-setup', 'Minimum staffing'], ['/payroll/components'], ['/payroll/gl-mappings'], ['/payroll/statutory-rules'], ['/assets/categories'],
  ['/services/types'], ['/admin/templates', 'Notification templates'], ['/admin/templates', 'Document templates'], ['/admin/announcements'],
  ['/admin/forms', 'Custom fields'], ['/admin/sequences']
]

async function createSamples(page: Page) {
  // The page's own calls carry the session; reuse their headers.
  const request = page.waitForRequest(r => r.url().includes('/api/v1/organization/') && !!r.headers().authorization)
  await page.goto('/organization')
  const { authorization, 'x-tenant': tenant } = (await request).headers()
  const headers = { authorization, 'x-tenant': tenant }
  const get = async (path: string) => (await page.request.get(`/api/v1${path}`, { headers })).json()
  const post = async (path: string, data: object) => {
    const r = await page.request.post(`/api/v1${path}`, { headers, data })
    expect(r.ok(), `${path}: ${await r.text()}`).toBe(true)
    return r.json()
  }
  const id = Date.now().toString(36).toUpperCase()
  const name = { en: `Sample ${id}`, ar: 'مثال' }
  const applies = { legalEntityIds: [], regionIds: [], countryCodes: [], isActive: true }
  const [department] = await get('/organization/departments')
  const [shift] = await get('/attendance/shifts')
  await post('/organization/teams', { departmentId: department.id, name: `Team ${id}`, isActive: true })
  await post('/organization/cost-centers', { code: `CC${id}`, name: `Cost centre ${id}`, isActive: true })
  await post('/organization/grades', { code: `G${id}`, name: `Grade ${id}`, level: 1, isActive: true })
  await post('/organization/positions', { code: `P${id}`, title: name, departmentId: department.id, headcount: 1, isActive: true })
  const dimensionId = await post('/organization/dimensions', { code: `D${id}`, name, isRequired: false, inJournal: true, order: 0, ...applies })
  await post('/organization/dimensions/values', { dimensionId, code: `V${id}`, name, ...applies })
  await post('/organization/regions', { code: `R${id}`, name, countryCodes: [], isActive: true })
  await post('/attendance/duty-posts', { code: `DP${id}`, name: `Post ${id}`, isActive: true })
  await post('/attendance/staffing-rules', { name: `Rule ${id}`, shiftId: shift.id, minimumStaff: 1, daysOfWeek: [], isActive: true })
  if (!(await get('/payroll/gl-mappings')).length) await post('/payroll/gl-mappings', { kind: 'Expense', account: '6000' })
  if (!(await get('/payroll/statutory-rules')).length) await post('/payroll/statutory-rules', { countryCode: 'AE', effectiveFrom: '2030-01-01', json: '{}' })
  // Through the form: its save path is not the list path.
  await page.goto('/admin/forms')
  await page.getByRole('button', { name: 'New', exact: true }).click()
  const dialog = page.getByRole('dialog')
  await dialog.locator('label[for=key] + *').locator('input').or(dialog.locator('input#key')).or(dialog.locator('label[for=key]').locator('xpath=..').locator('input')).first().fill(`field_${id.toLowerCase()}`)
  for (const i of [0, 1]) await dialog.locator('label[for=label]').locator('xpath=..').locator('input').nth(i).fill('Sample')
  await dialog.getByRole('button', { name: 'Save' }).click()
  await expect(dialog).toBeHidden()
}

test('every configuration record can be opened and saved', async ({ page }) => {
  test.setTimeout(300_000)
  await signIn(page, 'demo', 'admin@demo-hcm.example')
  await createSamples(page)
  for (const [path, tab] of SCREENS) await test.step(`${path} ${tab ?? ''}`, async () => {
    await page.goto(path)
    if (tab) await page.getByRole('tab', { name: tab, exact: true }).click()
    await page.locator('main tbody tr button:has(.pi-pencil):visible').first().click()
    const dialog = page.getByRole('dialog')
    await expect(dialog).toBeVisible()
    await page.waitForLoadState('networkidle')
    const saved = page.waitForResponse(r => ['POST', 'PUT'].includes(r.request().method()) && !r.url().includes('/auth/'))
    await dialog.locator('button[type=submit]').click()
    const response = await saved
    expect.soft(response.ok(), `${path} ${tab ?? ''}: ${response.status()} ${response.ok() ? '' : await response.text()}`).toBe(true)
  })
})
