import AxeBuilder from '@axe-core/playwright'
import type { Page } from '@playwright/test'
import { expect, test } from '../support/app'

const firstId = async (page: Page, path: string) => {
  const list = await page.evaluate(async (url) => (await fetch(`/api/v1${url}`)).json(), path) as { items: Array<{ id?: string; rfqId?: string }> }
  const item = list.items[0]
  expect(item, `a document in ${path}`).toBeTruthy()
  return (item!.id ?? item!.rfqId)!
}

/** Each role's screens. "{path}" stands for the id of the first document in that API list. */
const screens: Record<string, string[]> = {
  employee: ['/', '/requisitions', '/requisitions/new', '/requisitions/{/requisitions}', '/notifications', '/change-password'],
  manager: ['/', '/approvals', '/reports', '/reports?report=cycle', '/reports?report=commitments'],
  finance: ['/', '/budgets', '/budgets/{/budgets}', '/invoices', '/invoices/{/invoices?status=Exception}', '/invoices/{/invoices?status=Paid}', '/payments'],
  procurement: ['/', '/suppliers', '/suppliers/{/suppliers}', '/rfqs', '/rfqs/new', '/rfqs/{/rfqs?status=Awarded}', '/rfqs/{/rfqs?status=Evaluated}', '/purchase-orders', '/purchase-orders/{/purchase-orders?status=PartiallyReceived}', '/reports?report=suppliers'],
  receiving: ['/', '/receiving', '/receiving/new', '/receiving/new?orderId={/purchase-orders?status=PartiallyReceived}', '/receiving/{/goods-receipts}'],
  'supplier.ruangkerja': ['/', '/portal/invitations', '/portal/invitations/{/portal/invitations}', '/purchase-orders', '/purchase-orders/{/purchase-orders}', '/invoices', '/invoices/new', '/invoices/{/invoices}'],
  auditor: ['/', '/audit'],
  admin: ['/', '/admin/users', '/admin/departments', '/admin/cost-centres', '/admin/categories', '/admin/units', '/admin/budgets', '/admin/fiscal-years', '/admin/approval-thresholds'],
}

for (const [account, paths] of Object.entries(screens)) {
  test(`${account} screens fit every width and pass the accessibility checks`, async ({ as }) => {
    test.setTimeout(90_000)
    const page = await as(account, { viewport: { width: 1440, height: 900 } })
    const problems: string[] = []
    await page.goto('/')
    for (const template of paths) {
      const list = /\{(.+)\}/.exec(template)?.[1]
      const path = list ? template.replace(`{${list}}`, await firstId(page, list)) : template
      await page.goto(path)
      await expect(page.locator('h1')).toBeVisible()
      await page.waitForLoadState('networkidle')
      for (const width of [1440, 1024, 768, 390]) {
        await page.setViewportSize({ width, height: 900 })
        if (width === 1440 || width === 390) {
          const axe = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa']).analyze()
          for (const v of axe.violations) problems.push(`${template} at ${width}px ${v.id}: ${v.nodes.slice(0, 3).map((n) => n.target.join(' ')).join(' | ')}`)
        }
        const report = await page.evaluate((mobile) => ({
          overflow: document.documentElement.scrollWidth - document.documentElement.clientWidth,
          small: mobile ? [...document.querySelectorAll<HTMLElement>('main button:not(.link), main select, main input:not([type=checkbox])')]
            .filter((e) => e.offsetParent && !e.closest('.sr-only') && e.getBoundingClientRect().height < 43.5).map((e) => `${e.tagName} "${e.textContent?.trim().slice(0, 30)}" ${Math.round(e.getBoundingClientRect().height)}px`) : [],
        }), width === 390)
        if (report.overflow > 0) problems.push(`${template} at ${width}px overflows by ${report.overflow}px`)
        for (const target of report.small.slice(0, 4)) problems.push(`${template} small target: ${target}`)
      }
    }
    expect(problems).toEqual([])
  })
}
