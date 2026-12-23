// Captures the screens shown in the README from a running copy with demo data.
import { mkdirSync, readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { chromium } from '@playwright/test'

const baseURL = process.env.BASE_URL ?? 'http://localhost:5183'
const at = (path) => fileURLToPath(new URL(`../../../${path}`, import.meta.url))
const password = process.env.DEMO_PASSWORD ?? JSON.parse(readFileSync(at('src/BuyTrail.Api/App_Data/demo-credentials.json'), 'utf8')).password
mkdirSync(at('docs/screenshots'), { recursive: true })

const wide = { width: 1440, height: 900 }
const phone = { width: 390, height: 844 }
// "{list|field=value}" stands for the id of the first item in that API list whose field matches.
// An optional last entry prepares the page. Nothing is submitted.
const shots = [
  ['login', null, '/login', wide, (page) => page.getByText('Demo accounts (development only)').click()],
  ['new-request', 'employee', '/requisitions/new', wide, fillRequest],
  ['suppliers', 'procurement', '/suppliers', wide],
  ['payments', 'financemanager', '/payments', wide],
  ['notifications', 'procurement', '/notifications', wide],
  ['dashboard', 'finance', '/', wide],
  ['approvals', 'manager', '/approvals', wide],
  ['requisition', 'employee', '/requisitions/{/requisitions?pageSize=50|title=Laptops for the support team}', wide],
  ['budget-ledger', 'finance', '/budgets/{/budgets?pageSize=50|spent=28500}', wide],
  ['rfq-comparison', 'procurement', '/rfqs/{/rfqs?pageSize=50|title=Backup storage subscription}', wide],
  ['purchase-order', 'procurement', '/purchase-orders/{/purchase-orders?pageSize=50|title=Laptops for the support team}', wide],
  ['goods-receipt', 'receiving', '/receiving/new?orderId={/purchase-orders?pageSize=50|title=Barcode scanners for picking}', wide],
  ['invoice-exception', 'finance', '/invoices/{/invoices?status=Exception|status=Exception}', wide],
  ['reports', 'procurement', '/reports?report=suppliers', wide],
  ['audit', 'auditor', '/audit', wide],
  ['administration', 'admin', '/admin/users', wide],
  ['supplier-invitation', 'supplier.ruangkerja', '/portal/invitations/{/portal/invitations?pageSize=50|title=Training room tables}', wide],
  ['phone-dashboard', 'manager', '/', phone],
  ['phone-invoice', 'supplier.titan', '/invoices/{/invoices|status=PendingPaymentApproval}', phone],
]

async function fillRequest(page) {
  await page.getByLabel('Title').fill('Monitors for the design team')
  await page.getByLabel('Cost centre').selectOption({ index: 1 })
  await page.getByLabel('Budget category').selectOption({ label: 'IT equipment' })
  await page.getByLabel('Why is it needed?').fill('Four designers share two small screens. One each lets them compare drawings side by side.')
  await page.getByLabel('Item 1 description').fill('Monitor, 27 inch')
  await page.getByLabel('Item 1 specification').fill('QHD, USB-C, height adjustable')
  await page.getByLabel('Item 1 quantity').fill('4')
  await page.getByLabel('Item 1 unit price').fill('1250')
  await page.locator('h1').click()
}

// The first start migrates and seeds before it answers.
const ready = async () => (await fetch(`${baseURL}/api/v1/auth/demo-accounts`).catch(() => null))?.ok
for (let i = 0; !(await ready()); i++) {
  if (i === 90) throw new Error(`Nothing answered at ${baseURL}. Start the API and the web app first.`)
  await new Promise((resolve) => setTimeout(resolve, 1000))
}

// A quiet network is not enough on a busy computer, so wait until no placeholder is left.
async function settled(page, name) {
  await page.waitForFunction(() => ![...document.querySelectorAll('[role=status]')].some((e) => e.textContent.startsWith('Loading')), null, { timeout: 60_000 })
  if (await page.getByText(/ did not load$/).count()) throw new Error(`${name}: part of the page did not load.`)
}

const browser = await chromium.launch()
async function capture([name, account, template, viewport, prepare]) {
  const context = await browser.newContext({ baseURL, viewport, locale: 'en-GB', timezoneId: 'Asia/Kuala_Lumpur' })
  try {
    if (account) {
      const login = await context.request.post('/api/v1/auth/login', { data: { email: `${account}@buytrail.test`, password } })
      if (login.status() !== 204) throw new Error(`Sign-in as ${account} answered ${login.status()}.`)
    }
    let path = template
    const wanted = /\{(.+)\|(.+)=(.+)\}/.exec(template)
    if (wanted) {
      const { items } = await (await context.request.get(`/api/v1${wanted[1]}`)).json()
      const item = items.find((i) => String(i[wanted[2]]) === wanted[3])
      if (!item) throw new Error(`${name}: nothing in ${wanted[1]} has ${wanted[2]} "${wanted[3]}".`)
      path = template.replace(wanted[0], item.id ?? item.rfqId)
    }
    const page = await context.newPage()
    await page.goto(path)
    await page.locator('h1').waitFor()
    await page.waitForLoadState('networkidle')
    await settled(page, name)
    if (prepare) await prepare(page)
    await page.mouse.move(0, 0)
    await page.screenshot({ path: at(`docs/screenshots/${name}.png`) })
    console.log(name)
  } finally {
    await context.close()
  }
}
for (let i = 0; i < shots.length; i += 3) await Promise.all(shots.slice(i, i + 3).map(capture))
await browser.close()
