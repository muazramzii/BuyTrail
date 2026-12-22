import { expect, test as base, type Browser, type Page } from '@playwright/test'
import { password } from './environment'

export { expect }

interface Fixtures {
  /** Opens the app signed in as one of the demo accounts, in a browser context of its own. */
  as: (account: string, options?: Parameters<Browser['newContext']>[0]) => Promise<Page>
}

export const test = base.extend<Fixtures>({
  as: async ({ browser }, use) => {
    const problems: string[] = []
    const contexts: Array<{ close: () => Promise<void> }> = []
    await use(async (account, options) => {
      const context = await browser.newContext(options)
      contexts.push(context)
      const response = await context.request.post('/api/v1/auth/login', { data: { email: `${account}@procureflow.test`, password } })
      expect(response.status(), `sign in as ${account}`).toBe(204)
      const page = await context.newPage()
      page.on('pageerror', (error) => problems.push(`${account}: ${error.message}`))
      page.on('console', (message) => {
        if (message.type() === 'error' && !/Failed to load resource/.test(message.text())) problems.push(`${account}: ${message.text()}`)
      })
      return page
    })
    await Promise.all(contexts.map((context) => context.close()))
    expect(problems, 'errors in the browser console').toEqual([])
  },
})

export const unique = (title: string) => `${title} ${Date.now().toString(36)}${Math.floor(Math.random() * 1296).toString(36)}`

/** The document number is the last part of the page title's first word. */
export const referenceOf = async (page: Page) => (await page.title()).split(' ')[0]!

/** The status badge beside the document number. */
export const status = (page: Page, text: string) => expect(page.locator('main header').getByText(text, { exact: true })).toBeVisible()

export const toast = (page: Page, text: string | RegExp) => expect(page.locator('[aria-live]').getByText(text)).toBeVisible()

export interface NewRequest { title: string; quantity: number; price: number; category?: string; item?: string }

export async function raiseRequest(page: Page, { title, quantity, price, category = 'IT equipment', item = title }: NewRequest) {
  await page.goto('/requisitions/new')
  await page.getByLabel('Title').fill(title)
  await page.getByLabel('Cost centre').selectOption({ index: 1 })
  await page.getByLabel('Budget category').selectOption({ label: category })
  await page.getByLabel('Why is it needed?').fill('Needed for the end-to-end test of the buying process.')
  await page.getByLabel('Item 1 description').fill(item)
  await page.getByLabel('Item 1 quantity').fill(String(quantity))
  await page.getByLabel('Item 1 unit price').fill(String(price))
  await page.getByRole('button', { name: 'Submit' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Send for approval' }).click()
  await expect(page.getByRole('heading', { name: title })).toBeVisible()
  await status(page, 'With manager')
  const reference = await referenceOf(page)
  return { reference, url: new URL(page.url()).pathname }
}

export async function decide(page: Page, reference: string, action: 'Approve' | 'Send back' | 'Reject', reason?: string) {
  await page.goto(`/approvals?search=${reference}`)
  await expect(page.getByRole('main').getByRole('link', { name: reference })).toBeVisible()
  await page.getByRole('main').getByRole('button', { name: action, exact: true }).click()
  const dialog = page.getByRole('dialog')
  if (reason) await dialog.getByRole('textbox').fill(reason)
  await dialog.getByRole('button', { name: action, exact: true }).click()
  await toast(page, new RegExp(`${reference} was`))
}
