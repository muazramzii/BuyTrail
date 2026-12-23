import { password } from '../support/environment'
import { expect, test } from '../support/app'

test('signing in shows clear errors, then opens the page that was asked for', async ({ page }) => {
  await page.goto('/requisitions')
  await expect(page).toHaveURL(/\/login$/)
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page.getByText('Enter your email address.')).toBeVisible()
  await expect(page.getByText('Enter your password.')).toBeVisible()

  await page.getByLabel('Email').fill('employee@procureflow.test')
  await page.getByLabel('Password').fill('not-the-password')
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page.getByRole('alert')).toContainText(/email or password/i)

  await page.getByLabel('Password').fill(password)
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page).toHaveURL(/\/requisitions$/)
  await expect(page.getByRole('heading', { name: 'Purchase requests' })).toBeVisible()

  await page.getByRole('button', { name: /^Account/ }).click()
  await page.getByRole('button', { name: 'Sign out' }).click()
  await expect(page).toHaveURL(/\/login$/)
  await page.goto('/budgets')
  await expect(page).toHaveURL(/\/login$/)
})

test('the menu and pages follow the role', async ({ as }) => {
  const page = await as('employee')
  await page.goto('/')
  const menu = page.getByRole('navigation', { name: 'Main' })
  await expect(menu.getByRole('link', { name: 'Requests' })).toBeVisible()
  await expect(menu.getByRole('link', { name: 'Budgets' })).toHaveCount(0)
  await page.goto('/budgets')
  await expect(page.getByText('You do not have access to this page')).toBeVisible()
  await page.goto('/nowhere')
  await expect(page.getByText('There is no page at this address')).toBeVisible()
})

test('pages open in browsers where scrolling returns a promise', async ({ as }) => {
  const page = await as('employee')
  await page.addInitScript(() => {
    const scroll = window.scrollTo.bind(window) as (...position: unknown[]) => void
    window.scrollTo = ((...position: unknown[]) => Promise.resolve(scroll(...position))) as unknown as typeof window.scrollTo
  })
  await page.goto('/')
  await page.getByRole('navigation', { name: 'Main' }).getByRole('link', { name: 'Requests' }).click()
  await expect(page.getByRole('heading', { name: 'Purchase requests' })).toBeVisible()
})

test('an expired access token is renewed without interrupting the user', async ({ as }) => {
  const page = await as('employee')
  await page.goto('/')
  await page.context().clearCookies({ name: 'pf_at' })
  await page.getByRole('navigation', { name: 'Main' }).getByRole('link', { name: 'Requests' }).click()
  await expect(page.getByRole('heading', { name: 'Purchase requests' })).toBeVisible()
  await expect(page.getByRole('table')).toBeVisible()
  expect((await page.context().cookies()).some((c) => c.name === 'pf_at')).toBe(true)
})
