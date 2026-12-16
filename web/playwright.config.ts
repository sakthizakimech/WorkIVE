import { defineConfig, devices } from '@playwright/test'

/**
 * End-to-end tests against a running WorkIVE instance seeded with the demo data (Seed:Demo=true).
 *   E2E_BASE_URL  where the app is served (default http://localhost:8080)
 *   E2E_PASSWORD  the Seed:DemoPassword the instance was started with
 * The instance should allow more sign-ins than production (RateLimits__SensitivePerMinute=500).
 */
export default defineConfig({
  testDir: './e2e',
  timeout: 60_000,
  expect: { timeout: 15_000 },
  fullyParallel: false,
  workers: 1,
  retries: process.env.CI ? 1 : 0,
  reporter: process.env.CI ? [['list'], ['html', { open: 'never' }]] : 'list',
  use: {
    baseURL: process.env.E2E_BASE_URL ?? 'http://localhost:8080',
    trace: 'off',
    screenshot: 'only-on-failure',
    locale: 'en-GB',
    serviceWorkers: 'block'
  },
  projects: [
    { name: 'desktop', use: { ...devices['Desktop Chrome'] } },
    { name: 'phone', use: { ...devices['Pixel 7'] }, testMatch: /auth\.spec\.ts/ }
  ]
})
