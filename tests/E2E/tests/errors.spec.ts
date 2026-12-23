import AxeBuilder from '@axe-core/playwright'
import type { Page } from '@playwright/test'
import { password } from '../support/environment'
import { expect, test } from '../support/app'

// These pages are meant to log errors, so they do not use the fixture that fails on them.
const signIn = async (page: Page) =>
  expect((await page.request.post('/api/v1/auth/login', { data: { email: 'employee@procureflow.test', password } })).status()).toBe(204)

/** Changes one field of a real answer, so the screen that reads it breaks. */
const spoil = (page: Page, url: RegExp, change: object) => page.route(url, async (route) => {
  const response = await route.fetch()
  await route.fulfill({ response, json: { ...await response.json(), ...change } })
})

test('an error outside a page is explained, and reloading recovers', async ({ page }) => {
  await signIn(page)
  await spoil(page, /\/auth\/me$/, { roles: null })
  await page.goto('/requisitions')
  await expect(page.getByRole('heading', { name: 'This screen stopped working' })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Back to the dashboard' })).toBeVisible()
  await expect(page).toHaveTitle('Something went wrong | ProcureFlow')
  for (const width of [1440, 390]) {
    await page.setViewportSize({ width, height: 900 })
    const axe = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa']).analyze()
    expect(axe.violations.map((v) => v.id), `accessibility at ${width}px`).toEqual([])
    expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth), `overflow at ${width}px`).toBe(0)
  }
  expect((await page.getByRole('button', { name: 'Reload the page' }).boundingBox())!.height).toBeGreaterThanOrEqual(43.5)

  await page.unrouteAll({ behavior: 'wait' })
  await page.getByRole('button', { name: 'Reload the page' }).click()
  await expect(page.getByRole('heading', { name: 'Purchase requests' })).toBeVisible()
})

test('an error inside a page keeps the menu working', async ({ page }) => {
  await signIn(page)
  await spoil(page, /\/notifications\?.*pageSize=20/, { items: null })
  await page.goto('/notifications')
  await expect(page.getByRole('alert')).toContainText('The page did not load')
  await page.getByRole('navigation', { name: 'Main' }).getByRole('link', { name: 'Requests' }).click()
  await expect(page.getByRole('heading', { name: 'Purchase requests' })).toBeVisible()
  await expect(page.getByRole('alert')).toHaveCount(0)
})
