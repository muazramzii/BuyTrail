import { expect, raiseRequest, test, unique } from '../support/app'

test('a manager is told about a new request while the page is open', async ({ as }) => {
  const manager = await as('manager.ops')
  await manager.goto('/')
  await expect(manager.getByRole('heading', { level: 1 })).toBeVisible()
  await manager.waitForLoadState('networkidle')

  const { reference } = await raiseRequest(await as('employee.ops'), { title: unique('Hand pallet truck'), quantity: 1, price: 900, category: 'Warehouse equipment' })
  const message = manager.locator('[aria-live]').getByRole('link', { name: new RegExp(reference) })
  await expect(message).toBeVisible({ timeout: 20_000 })
  await expect(manager.getByRole('button', { name: /^Notifications, \d+ unread/ })).toBeVisible()
  await message.click()
  await expect(manager).toHaveURL(/\/approvals/)

  await manager.goto('/notifications')
  const entry = manager.getByRole('listitem').filter({ hasText: reference })
  await expect(entry).toBeVisible()
})
