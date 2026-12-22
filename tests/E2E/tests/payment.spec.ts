import { acknowledgedOrder, bill, decide, expect, receive, status, test, toast, unique } from '../support/app'

test('a purchase runs from request to payment through two deliveries', async ({ as }) => {
  test.setTimeout(120_000)
  const [flow, receiving, director] = await Promise.all([
    acknowledgedOrder(as, unique('Docking stations'), { quantity: 2, price: 200 }), as('receiving'), as('financemanager'),
  ])
  const { order, technova, finance, procurement } = flow

  await receive(receiving, order.url, { accepted: 1, rejected: 1, why: 'Cracked casing' })
  await receiving.goto(order.url)
  await status(receiving, 'Partially received')
  await receive(receiving, order.url, { accepted: 1 })
  await receiving.goto(order.url)
  await status(receiving, 'Received')

  const invoice = await bill(technova, order.url, { 'Your invoice number': unique('TN') })
  await status(technova, 'Payment approval')
  await decide(director, invoice.reference, 'Approve')

  await director.goto(invoice.url)
  await status(director, 'Ready to pay')
  await expect(director.getByRole('button', { name: 'Record payment' })).toHaveCount(0)

  const pay = async (amount: string) => {
    await finance.getByRole('button', { name: 'Record payment' }).click()
    const dialog = finance.getByRole('dialog')
    await dialog.getByLabel('Amount (RM)').fill(amount)
    await dialog.getByLabel('Bank or cheque reference').fill(unique('TRX'))
    await dialog.getByRole('button', { name: 'Record payment' }).click()
  }
  await finance.goto('/payments')
  await finance.getByRole('link', { name: invoice.reference }).click()
  await pay('401')
  await expect(finance.getByText('More than what is unpaid.')).toBeVisible()
  await finance.keyboard.press('Escape')
  await pay('150')
  await status(finance, 'Partially paid')
  await pay('250')
  await status(finance, 'Paid')

  await procurement.goto(order.url)
  await procurement.getByRole('button', { name: 'Close order' }).click()
  await procurement.getByRole('dialog').getByRole('button', { name: 'Close order' }).click()
  await toast(procurement, 'The order was updated.')
  await status(procurement, 'Closed')
})

test('an overpriced invoice is blocked, corrected and matched', async ({ as }) => {
  test.setTimeout(120_000)
  const [flow, receiving] = await Promise.all([acknowledgedOrder(as, unique('Webcams'), { quantity: 1, price: 90 }), as('receiving')])
  const { order, technova, finance } = flow
  await receive(receiving, order.url, { accepted: 1 })

  const invoice = await bill(technova, order.url, { 'Your invoice number': unique('TN'), 'Unit price, item 1': '95' })
  await status(technova, 'Match exception')

  await finance.goto(invoice.url)
  await expect(finance.getByText('This difference cannot be accepted')).toBeVisible()
  await expect(finance.getByRole('button', { name: 'Accept difference' })).toHaveCount(0)
  await finance.getByRole('button', { name: 'Ask for a correction' }).click()
  await finance.getByRole('dialog').getByRole('textbox').fill('Please bill the agreed price of RM 90.00.')
  await finance.getByRole('dialog').getByRole('button', { name: 'Send back' }).click()
  await expect(finance.getByText('Waiting for the supplier to correct this invoice')).toBeVisible()

  await technova.reload()
  await expect(technova.getByText('Please bill the agreed price of RM 90.00.')).toBeVisible()
  await technova.getByRole('link', { name: 'Edit' }).click()
  await technova.getByLabel('Unit price, item 1').fill('90')
  await technova.getByRole('button', { name: 'Submit invoice' }).click()
  await technova.getByRole('dialog').getByRole('button', { name: 'Submit invoice' }).click()
  await status(technova, 'Payment approval')
})
