# Decisions

Choices made where the specification left room.

## Requests and approvals

- A request has one budget category, so it draws on one budget. Mixed purchases need one request each.
- The budget year is the open fiscal year that contains the submission date in Malaysian time.
- A request goes to the department manager, then to finance. If the manager is the requester, the department's alternate approver decides. Nobody can approve their own request.
- Administrators can add approval steps above an amount. The demo adds the finance manager from RM 50,000.
- Budget is checked at the finance step and reserved at final approval.
- A requester can withdraw a request until it is approved. After that, finance or procurement can cancel it if no RFQ is active.

## Sourcing and orders

- Quotations stay sealed until the RFQ closes, for procurement as well.
- An approved order stays in Pending approval until procurement issues it, because issuing is what commits the budget.
- If an order costs more than the reservation, finance approval reserves the difference or fails when the budget is short.
- An amendment can change quantity, price, shipping and delivery date. Other changes need a new order.
- Cancelling an order can reopen sourcing for the same request.
- Only procurement can close an order or close it short.

## Deliveries, invoices and payments

- Only accepted goods can be billed. Rejected goods stay open on the order until they are replaced or the order is closed short.
- A quantity mismatch, or a total above the commitment, can never be waived. A price, tax or shipping difference can be accepted with a reason if it stays within the commitment.
- When an order is billed in parts, the last invoice carries the rounding difference in tax, so the parts add up to the order.
- Refusing a payment returns the invoice to finance as an exception.
- The person who approved a payment cannot record it.

## Platform

- The audit screen hides sign-ins until you tick a box, because they bury the business events.
- Live messages do not pop up while a form or dialog is open. The bell still counts them.
- If two people edit the same record, the second save is refused and that person's input stays on screen.
- The web app has a light theme only. The specification fixes one palette.
- The README gives a public demo password to set before the first start. Without it, the API makes one up. Neither applies outside Development.
- The development web server uses port 5183, because 5173 is Vite's default and often taken.
