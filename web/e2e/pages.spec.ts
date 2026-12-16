import { expect, test, type Page } from '@playwright/test'
import { signIn, watchErrors } from './helpers'

interface MenuNode { route: string | null; children: MenuNode[] }

/** Signs in and returns every route in the user's menu, read from the /me response the app loads. */
async function menuRoutes(page: Page, organization: string, email: string) {
  const me = page.waitForResponse(r => r.url().endsWith('/api/v1/me') && r.ok())
  await signIn(page, organization, email)
  const menu: MenuNode[] = (await (await me).json()).menu
  const out: string[] = []
  const walk = (ns: MenuNode[]) => ns.forEach(n => { if (n.route && !n.route.startsWith('http')) out.push(n.route); walk(n.children) })
  walk(menu)
  return [...new Set(out)]
}

for (const [organization, email] of [['demo', 'admin@demo-hcm.example'], ['demo', 'employee@demo-hcm.example'], ['mnc', 'uk.hr@mnc-hcm.example']]) {
  test(`every menu page opens without errors for ${email}`, async ({ page }) => {
    test.setTimeout(240_000)
    const errors = watchErrors(page)
    const routes = await menuRoutes(page, organization, email)
    expect(routes.length).toBeGreaterThan(3)
    for (const route of routes) {
      await page.goto(route)
      await page.waitForLoadState('networkidle')
      await expect(page.locator('main'), route).toBeVisible()
      await expect(page.getByText('Something went wrong'), route).toHaveCount(0)
      expect(errors, `after opening ${route}`).toEqual([])
    }
  })
}
