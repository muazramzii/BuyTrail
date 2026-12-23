import { expect, it } from 'vitest'
import { actionLabel } from './timeline'

it('names audit actions in the words the screens use', () => {
  expect(['requisition.manager_approved', 'rfq.closed', 'cost_centre.created', 'order.short_closed', 'auth.login'].map(actionLabel))
    .toEqual(['Request manager approved', 'RFQ closed', 'Cost centre created', 'Order short closed', 'Signed in'])
})
