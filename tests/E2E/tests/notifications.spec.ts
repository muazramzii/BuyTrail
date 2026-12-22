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

for (const width of [1280, 390]) {
  test(`live messages stay out of the way at ${width} px`, async ({ as }) => {
    const [employee, manager] = await Promise.all([as('employee.ops'), as('manager.ops', { viewport: { width, height: 720 } })])
    const request = { quantity: 1, price: 400, category: 'Warehouse equipment' }
    const waiting = await raiseRequest(employee, { ...request, title: unique('Dock ramp') })

    // Over a decision, the message sits above the buttons.
    await manager.goto(`/approvals?search=${waiting.reference}`)
    const approve = manager.getByRole('button', { name: 'Approve', exact: true })
    if (width < 768) await manager.getByRole('main').getByRole('button', { name: new RegExp(waiting.reference) }).click()
    await expect(approve).toBeVisible()
    await manager.waitForLoadState('networkidle')
    const second = await raiseRequest(employee, { ...request, title: unique('Dock light') })
    await expect(manager.locator('[aria-live]').getByRole('link', { name: new RegExp(second.reference) })).toBeVisible({ timeout: 20_000 })
    await approve.click({ trial: true, timeout: 2_000 })

    // Over a form, nothing pops up and only the bell changes.
    await manager.goto('/requisitions/new')
    const bell = manager.getByRole('button', { name: /^Notifications/ })
    await expect(bell).toHaveAccessibleName(/unread/)
    const before = await bell.getAttribute('aria-label') ?? await bell.innerText()
    await manager.waitForLoadState('networkidle')
    const third = await raiseRequest(employee, { ...request, title: unique('Dock seal') })
    await expect.poll(async () => await bell.getAttribute('aria-label') ?? await bell.innerText(), { timeout: 20_000 }).not.toBe(before)
    await expect(manager.locator('[aria-live]').getByText(third.reference)).toHaveCount(0)
    await manager.getByRole('button', { name: 'Submit' }).click({ trial: true, timeout: 2_000 })
  })
}
