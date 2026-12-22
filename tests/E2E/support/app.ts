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

/** Reads the document number from the page title, once the page for that kind of document is open. */
export async function referenceOf(page: Page, kind: 'REQ' | 'RFQ' | 'PO' | 'INV') {
  await expect(page).toHaveTitle(new RegExp(`^${kind}-`))
  return (await page.title()).split(' ')[0]!
}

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
  const reference = await referenceOf(page, 'REQ')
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

/** Takes an approved request through an RFQ, two sealed quotes, scoring and an approved award. */
export async function sourceAndAward(pages: { procurement: Page; manager: Page; suppliers: Array<{ page: Page; name: string; price: number }> }, requestUrl: string) {
  const { procurement, manager, suppliers } = pages
  await procurement.goto(requestUrl)
  await procurement.getByRole('button', { name: 'Start RFQ' }).click()
  await expect(procurement).toHaveURL(/\/rfqs\/[0-9a-f-]{36}$/)
  const id = procurement.url().split('/').pop()!
  const deadline = new Date(Date.now() + 8 * 3_600_000 + 2 * 86_400_000).toISOString().slice(0, 16)
  await procurement.getByLabel('Quotation deadline').fill(deadline)
  for (const s of suppliers) await procurement.getByLabel(s.name).check()
  await procurement.getByRole('button', { name: 'Publish to suppliers' }).click()
  await procurement.getByRole('dialog').getByRole('button', { name: 'Publish' }).click()
  await status(procurement, 'Open for quotes')
  const reference = await referenceOf(procurement, 'RFQ')

  for (const s of suppliers) {
    await s.page.goto(`/portal/invitations/${id}`)
    await s.page.getByLabel('Unit price for item 1').fill(String(s.price))
    for (const [label, value] of [['Delivery (days)', '7'], ['Warranty (months)', '12'], ['Payment terms (days)', '30']]) await s.page.getByLabel(label!).fill(value!)
    await s.page.getByRole('button', { name: 'Submit quotation' }).click()
    await s.page.getByRole('dialog').getByRole('button', { name: 'Submit quotation' }).click()
    await status(s.page, 'Quote submitted')
  }

  await procurement.reload()
  await expect(procurement.getByText(`${suppliers.length} of ${suppliers.length} suppliers have quoted`)).toBeVisible()
  await procurement.getByRole('button', { name: 'Close now' }).click()
  await procurement.getByRole('dialog').getByRole('button', { name: 'Close RFQ' }).click()
  await procurement.getByRole('button', { name: 'Score quotations' }).click()
  await expect(procurement.getByText('Best score', { exact: true })).toBeVisible()
  const best = suppliers.reduce((a, b) => (b.price < a.price ? b : a))
  await procurement.getByRole('button', { name: `Propose award to ${best.name}` }).click()
  await procurement.getByRole('dialog').getByRole('textbox').fill('Lowest price with the same delivery and warranty.')
  await procurement.getByRole('dialog').getByRole('button', { name: 'Send for approval' }).click()
  await status(procurement, 'Award in approval')
  await decide(manager, reference, 'Approve')
  return { reference, url: `/rfqs/${id}` }
}

/** Creates the order from an approved award, has finance approve it, and issues it. */
export async function orderAndIssue({ procurement, finance }: { procurement: Page; finance: Page }, rfqUrl: string) {
  await procurement.goto(rfqUrl)
  await procurement.getByRole('button', { name: 'Create purchase order' }).click()
  await expect(procurement).toHaveURL(/\/purchase-orders\//)
  const url = new URL(procurement.url()).pathname
  await procurement.getByRole('button', { name: 'Submit for approval' }).click()
  await procurement.getByRole('dialog').getByRole('button', { name: 'Send for approval' }).click()
  await status(procurement, 'In approval')
  const reference = await referenceOf(procurement, 'PO')
  await decide(finance, reference, 'Approve')
  await procurement.goto(url)
  await procurement.getByRole('button', { name: 'Issue to supplier' }).click()
  await procurement.getByRole('dialog').getByRole('button', { name: 'Issue order' }).click()
  await status(procurement, 'Issued')
  return { reference, url }
}

export const itSuppliers = { technova: 'TechNova Solutions', bytebridge: 'ByteBridge' }

/** Drives a fresh request all the way to an order that TechNova has acknowledged. */
export async function acknowledgedOrder(as: Fixtures['as'], title: string, { quantity, price }: { quantity: number; price: number }) {
  const [employee, manager, finance, procurement, technova, bytebridge] = await Promise.all(
    ['employee', 'manager', 'finance', 'procurement', 'supplier.technova', 'supplier.bytebridge'].map((account) => as(account)))
  const request = await raiseRequest(employee!, { title, quantity, price: price + 10 })
  await decide(manager!, request.reference, 'Approve')
  await decide(finance!, request.reference, 'Approve')
  const rfq = await sourceAndAward({
    procurement: procurement!, manager: manager!,
    suppliers: [{ page: technova!, name: itSuppliers.technova, price }, { page: bytebridge!, name: itSuppliers.bytebridge, price: price + 5 }],
  }, request.url)
  const order = await orderAndIssue({ procurement: procurement!, finance: finance! }, rfq.url)
  await technova!.goto(order.url)
  await technova!.getByRole('button', { name: 'Acknowledge' }).click()
  await technova!.getByRole('dialog').getByRole('button', { name: 'Acknowledge' }).click()
  await status(technova!, 'Acknowledged')
  return { request, rfq, order, employee: employee!, manager: manager!, finance: finance!, procurement: procurement!, technova: technova!, bytebridge: bytebridge! }
}

export async function receive(page: Page, orderUrl: string, { accepted, rejected = 0, why = '' }: { accepted: number; rejected?: number; why?: string }) {
  await page.goto(orderUrl)
  await page.getByRole('link', { name: 'Record delivery' }).click()
  await page.getByLabel('Accepted, item 1').fill(String(accepted))
  await page.getByLabel('Rejected, item 1', { exact: true }).fill(String(rejected))
  if (rejected) await page.getByLabel('Why rejected, item 1').fill(why)
  await page.getByRole('button', { name: 'Post receipt' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Post receipt' }).click()
  await status(page, 'Posted')
}

/** Bills an order from the supplier portal and returns the invoice's page. */
export async function bill(page: Page, orderUrl: string, fields: Record<string, string>) {
  await page.goto(orderUrl)
  await page.getByRole('link', { name: 'Create invoice' }).click()
  for (const [label, value] of Object.entries(fields)) await page.getByLabel(label).fill(value)
  await page.getByRole('button', { name: 'Submit invoice' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Submit invoice' }).click()
  await expect(page).toHaveURL(/\/invoices\/[0-9a-f-]{36}$/)
  return { reference: await referenceOf(page, 'INV'), url: new URL(page.url()).pathname }
}
