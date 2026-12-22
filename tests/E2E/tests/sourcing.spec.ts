import { acknowledgedOrder, decide, expect, raiseRequest, status, test, toast, unique } from '../support/app'

test('sealed quotes are compared, awarded, ordered, acknowledged and amended', async ({ as }) => {
  test.setTimeout(90_000)
  const title = unique('Label printers')
  const { request, rfq, order, finance, procurement, technova, bytebridge } = await acknowledgedOrder(as, title, { quantity: 2, price: 140 })

  await bytebridge.goto('/portal/invitations')
  await expect(bytebridge.getByRole('row', { name: new RegExp(rfq.reference) })).toContainText('Not selected')
  await bytebridge.goto(order.url)
  await expect(bytebridge.getByText('This purchase order could not be found')).toBeVisible()
  await expect(technova.getByText(request.reference)).toHaveCount(0)

  await procurement.goto(order.url)
  const pdf = procurement.waitForEvent('download')
  await procurement.getByRole('button', { name: 'PDF', exact: true }).click()
  expect((await pdf).suggestedFilename()).toContain(order.reference)

  await procurement.getByRole('button', { name: 'Amend' }).click()
  const dialog = procurement.getByRole('dialog')
  await dialog.getByLabel('Why does the order change?').fill('One more printer is needed.')
  await dialog.getByLabel('Quantity, item 1').fill('3')
  await expect(dialog.getByText('RM 420.00')).toBeVisible()
  await dialog.getByRole('button', { name: 'Send for approval' }).click()
  await expect(procurement.getByText('Version 2 is waiting for finance')).toBeVisible()
  await decide(finance, order.reference, 'Approve')
  await procurement.reload()
  await procurement.getByRole('button', { name: 'Issue amendment' }).click()
  await procurement.getByRole('dialog').getByRole('button', { name: 'Issue amendment' }).click()
  await toast(procurement, 'The order was updated.')
  await status(procurement, 'Issued')
  await expect(procurement.getByRole('main')).toContainText('RM 420.00')
})

test('procurement adds a supplier and sees a duplicate code refused', async ({ as }) => {
  const page = await as('procurement')
  const code = unique('S').replace(' ', '').slice(0, 18).toUpperCase()
  const fill = async () => {
    await page.goto('/suppliers')
    await page.getByRole('button', { name: 'Add supplier' }).click()
    const dialog = page.getByRole('dialog')
    for (const [label, value] of [['Supplier code', code], ['Company name', `Kedai ${code}`], ['Registration number', code], ['Tax number', `T-${code}`], ['Contact person', 'Nurul Huda'], ['Email', 'sales@example.test'], ['Phone', '03-1234 5678'], ['Address', '12 Jalan Ampang, 50450 Kuala Lumpur']])
      await dialog.getByLabel(label!).fill(value!)
    await dialog.getByLabel('Office supplies').check()
    await dialog.getByRole('button', { name: 'Save supplier' }).click()
    return dialog
  }
  await fill()
  await toast(page, `Kedai ${code} was saved.`)
  const dialog = await fill()
  await expect(dialog.getByText('Another supplier uses this code.')).toBeVisible()
  await page.keyboard.press('Escape')
  await expect(dialog).toHaveCount(0)
})

test('a draft RFQ keeps what was typed when a colleague saves first', async ({ as }) => {
  const [employee, manager, finance, mine, colleague] = await Promise.all([as('employee.hr'), as('manager.hr'), as('finance'), as('procurement'), as('procurement')])
  const title = unique('Desk lamps')
  const request = await raiseRequest(employee, { title, quantity: 1, price: 60, category: 'Office supplies' })
  await decide(manager, request.reference, 'Approve')
  await decide(finance, request.reference, 'Approve')
  await mine.goto(request.url)
  await mine.getByRole('button', { name: 'Start RFQ' }).click()
  await expect(mine).toHaveURL(/\/rfqs\/[0-9a-f-]{36}$/)

  await mine.getByLabel('Terms for suppliers').fill('Deliver before noon.')
  await mine.getByRole('button', { name: 'Save draft' }).click()
  await expect(mine.getByRole('button', { name: 'Save draft' })).toBeDisabled()
  await colleague.goto(mine.url())
  await colleague.getByLabel('Terms for suppliers').fill('Deliver after noon.')
  await colleague.getByRole('button', { name: 'Save draft' }).click()
  await expect(colleague.getByRole('button', { name: 'Save draft' })).toBeDisabled()

  await mine.getByLabel('Terms for suppliers').fill('Deliver on Friday.')
  await mine.getByRole('button', { name: 'Save draft' }).click()
  await expect(mine.getByRole('main').getByText('This record was changed by someone else. Reload it and try again.')).toBeVisible()
  await expect(mine.getByLabel('Terms for suppliers')).toHaveValue('Deliver on Friday.')
})
