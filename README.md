# BuyTrail

BuyTrail runs a company's purchases from the first request to the final payment: request, approval, budget, quotation, award, purchase order, delivery, invoice match and payment. Every amount is checked against a budget ledger, and every step is recorded.

It serves one company with several departments. Amounts are in MYR, times are stored in UTC and shown in Malaysian time. Payments are recorded by hand; no bank transfer or email is sent.

![Finance dashboard with open approvals, spend by month and budget use](docs/screenshots/dashboard.png)

[Run it locally](#run-it-locally) · [Demo accounts](#demo-accounts) · [Screens](#screens) · [Walkthrough](#demo-walkthrough) · [Architecture](#architecture) · [API](#api)

## Run it locally

You need:

- .NET SDK 10.0.4xx (`global.json` picks it)
- Node.js 22.13 or later
- SQL Server LocalDB on Windows, or any SQL Server 2019 or later

**1. Get the code.**

```powershell
git clone https://github.com/muazramzii/BuyTrail.git
```

```powershell
cd BuyTrail
```

**2. Choose the demo password.** Do this before the first start, in the terminal that will run the API.

```powershell
$env:Seed__DemoPassword = "BuyTrail-Demo-2026"
```

**3. Start the API.** The first start creates the database, applies the migrations and adds demo data, which takes about a minute.

```powershell
dotnet run --project src/BuyTrail.Api
```

**4. Start the web app** in a second terminal. The first command is needed only once.

```powershell
npm ci --prefix src/BuyTrail.Web
```

```powershell
npm run dev --prefix src/BuyTrail.Web
```

**5. Open <http://localhost:5183>** and sign in with an account from the next section.

If the SDK is installed only for your user, put it first on the path in each new terminal:

```powershell
$env:DOTNET_ROOT = "$HOME\.dotnet"; $env:Path = "$HOME\.dotnet;$env:Path"
```

To use another SQL Server, set `ConnectionStrings__BuyTrail`.

### With Docker Compose

Copy `.env.example` to `.env`, fill it in, then run:

```powershell
docker compose up --build
```

Open <http://localhost:8080>. This is a local demo stack with demo accounts, and its ports are open only to your own computer.

> CI builds the app image on every push. The whole Compose stack has not been run yet.

## Demo accounts

Every account uses the password you chose in step 2:

```text
BuyTrail-Demo-2026
```

| Email | Role | What to look at |
| --- | --- | --- |
| `employee@buytrail.test` | Employee, Information Technology | Own requests |
| `manager@buytrail.test` | Department manager, Information Technology | Approvals for one department |
| `finance@buytrail.test` | Finance officer | Budget review, invoice exceptions, payment recording |
| `financemanager@buytrail.test` | Finance manager | Payment approval |
| `procurement@buytrail.test` | Procurement officer | Suppliers, RFQs, orders |
| `receiving@buytrail.test` | Receiving officer | Deliveries |
| `auditor@buytrail.test` | Auditor | Audit trail and reports, read only |
| `admin@buytrail.test` | Administrator | Users, reference data, approval limits |
| `supplier.technova@buytrail.test` | Supplier | Own invitations, orders and invoices |

<details>
<summary>More accounts</summary>

| Email | Role |
| --- | --- |
| `employee.hr@buytrail.test`, `employee.ops@buytrail.test` | Employee, Human Resources and Operations |
| `manager.hr@buytrail.test`, `manager.ops@buytrail.test` | Department manager, Human Resources and Operations |
| `director@buytrail.test` | Department manager, Finance |
| `supplier.bytebridge@buytrail.test`, `supplier.klcomputing@buytrail.test`, `supplier.perdana@buytrail.test`, `supplier.ruangkerja@buytrail.test`, `supplier.titan@buytrail.test`, `supplier.selamat@buytrail.test` | Supplier |

</details>

If you skipped step 2, the API made up a password and saved it in `src/BuyTrail.Api/App_Data/demo-credentials.json`, which git ignores. To choose one afterwards, [drop the database](#database-and-migrations) and start again from step 2.

These accounts exist only in Development, and the password is public. Do not put a Development copy on the internet.

## Screens

The screens follow one purchase, in the order people use them.

### 1. Sign in

The demo list fills in the email for you. It appears only in Development.

![Sign-in page with the list of demo accounts open](docs/screenshots/login.png)

### 2. Ask for something

`employee` describes the need, picks the budget category and lists the items. The total updates while typing.

![New request form filled in for four monitors](docs/screenshots/new-request.png)

### 3. Follow the request

The strip at the top links the request to its RFQ and order. Progress shows who approved it and when.

![Approved laptop request with its progress](docs/screenshots/requisition.png)

### 4. Approve it

`manager` sees what each request does to the budget before deciding.

![Approval inbox with budget impact](docs/screenshots/approvals.png)

### 5. Choose suppliers

`procurement` keeps the supplier list and invites suppliers from it.

![Supplier list](docs/screenshots/suppliers.png)

### 6. Send a quotation

A supplier sees only its own invitation, never the other bidders.

![Quotation form for a supplier](docs/screenshots/supplier-invitation.png)

### 7. Compare quotations

Prices stay sealed until the RFQ closes. Then `procurement` scores them side by side and proposes an award.

![Quotations compared side by side](docs/screenshots/rfq-comparison.png)

### 8. Order it

The order carries the agreed price and terms, and can be downloaded as a PDF.

![Purchase order with its trail](docs/screenshots/purchase-order.png)

### 9. Record the delivery

`receiving` counts what arrived, in one delivery or several, and notes anything rejected.

![Recording a delivery](docs/screenshots/goods-receipt.png)

### 10. Match the invoice

The invoice is compared with the order and the delivery. This one bills more than was accepted, so it cannot be paid.

![Three-way match that blocks an invoice](docs/screenshots/invoice-exception.png)

### 11. Pay it

`financemanager` approves and `finance` records the payment. One person cannot do both.

![Payments list](docs/screenshots/payments.png)

### 12. See where the money went

Each reservation, commitment and payment is a line in the ledger.

![Budget ledger for the laptop purchase](docs/screenshots/budget-ledger.png)

### 13. Keep up

Notifications link to the document that needs attention.

![Notification list](docs/screenshots/notifications.png)

### 14. Report

Spend, budgets and supplier performance, with CSV export.

![Supplier performance report](docs/screenshots/reports.png)

### 15. Check the trail

`auditor` can read who did what and when, and change nothing.

![Audit trail](docs/screenshots/audit.png)

### 16. Manage users and limits

`admin` looks after people, departments, categories, budgets and approval limits.

![User administration](docs/screenshots/administration.png)

### 17. On a phone

| Manager's dashboard | Supplier's invoice |
| --- | --- |
| ![Dashboard on a phone](docs/screenshots/phone-dashboard.png) | ![Invoice on a phone](docs/screenshots/phone-invoice.png) |

To take the pictures again, start both apps, set `DEMO_PASSWORD` to the demo password and run `npm run screenshots --prefix tests/E2E`.

## Demo walkthrough

Account names below leave out `@buytrail.test`.

**See a finished purchase.** Sign in as `finance` and open Budgets, then Information Technology, IT equipment. The department had RM 100,000 and asked for ten laptops estimated at RM 30,000. Three suppliers quoted RM 29,500, RM 28,500 and RM 30,000. The order went to ByteBridge for RM 28,500, arrived as six and then four, and was invoiced and paid. The ledger shows each movement and ends with RM 71,500 available, RM 28,500 spent and nothing reserved or committed.

**See a blocked invoice.** Still as `finance`, open the invoice for Barcode scanners for picking. The supplier billed 14 units but only 12 were accepted, so it cannot be paid. The only ways forward are a correction, a new match or a rejection.

**Run one yourself.** Use a private window for each person.

1. `employee`: Requests, New request. Pick the IT equipment category, add an item and submit.
2. `manager`: Approvals, Approve. Then `finance` approves the budget review, which reserves the money.
3. `procurement`: open the request, Start RFQ, choose suppliers and a deadline, Publish to suppliers.
4. `supplier.technova` and `supplier.bytebridge`: Quote invitations, enter a price and submit. Neither can see the other, and procurement sees no prices until the RFQ closes.
5. `procurement`: Close now, Score quotations, Propose award. `manager` approves the award.
6. `procurement`: Create purchase order, Submit for approval. `finance` approves it, then `procurement` chooses Issue to supplier. The reservation becomes a commitment and any surplus is released.
7. The winning supplier: Acknowledge the order.
8. `receiving`: Record delivery for part of the order, then again for the rest.
9. The supplier: Create invoice, then submit it. The match runs at once.
10. `financemanager` approves the payment. `finance` records it, in one or more parts.
11. `procurement`: Close order. `auditor` can now follow the whole trail.

## Tests

Install the browser test packages once:

```powershell
npm ci --prefix tests/E2E
```

```powershell
npx --prefix tests/E2E playwright install chromium
```

| Suite | Command | What it covers |
| --- | --- | --- |
| Domain | `dotnet test tests/BuyTrail.UnitTests` | Money, ledger, status rules, scoring, matching |
| Integration | `dotnet test tests/BuyTrail.IntegrationTests` | The API against a real SQL Server, including races for the same budget, invoice and payment |
| Web | `npm test --prefix src/BuyTrail.Web` | Formatting, the API client, dialogs and messages |
| Browser | `npm run build --prefix src/BuyTrail.Web`, then `npm test --prefix tests/E2E` | Full journeys per role, page widths from 390 to 1440 px, accessibility checks |

Integration tests create and drop their own databases. Set `BUYTRAIL_TEST_SQL` to use a server other than LocalDB. Browser tests keep theirs in `BuyTrail_E2E`; set `E2E_CONNECTION` to move it.

`.github/workflows/ci.yml` runs all four suites, a format check, a check that the migrations match the model, and an image build.

## Database and migrations

In Development the API applies migrations when it starts. To do it yourself:

```powershell
dotnet tool restore
```

```powershell
dotnet ef database update --project src/BuyTrail.Infrastructure --startup-project src/BuyTrail.Infrastructure
```

Add a migration after changing the model:

```powershell
dotnet ef migrations add YourChange --project src/BuyTrail.Infrastructure --startup-project src/BuyTrail.Infrastructure
```

These commands use LocalDB unless `ConnectionStrings__BuyTrail` is set. Demo data is added only to an empty database, only in Development, and goes through the same services as real use. To start again, drop the database and restart the API:

```powershell
dotnet ef database drop --project src/BuyTrail.Infrastructure --startup-project src/BuyTrail.Infrastructure
```

## Architecture

```mermaid
flowchart LR
  Browser["React app"] -->|"/api/v1, cookies"| Api
  Browser <-->|"SignalR"| Api
  subgraph Server
    Api["Api: endpoints, sign-in, CSRF, errors"] --> Application["Application: use cases, permissions, queries"]
    Application --> Domain["Domain: entities, money, invariants"]
    Infrastructure["Infrastructure: EF Core, Identity, PDF, jobs, files"] --> Application
    Api --> Infrastructure
  end
  Infrastructure --> Sql[("SQL Server")]
  Infrastructure --> Files[("Attachment folder")]
```

| Project | Holds |
| --- | --- |
| `src/BuyTrail.Domain` | Entities and the rules that must always hold: budget balances, status changes, matching, scoring |
| `src/BuyTrail.Application` | One service per area, permissions, who can see which record, audit and outbox |
| `src/BuyTrail.Infrastructure` | Database, migrations, Identity, tokens, PDF, file storage, background jobs, demo data |
| `src/BuyTrail.Api` | Endpoints, middleware, SignalR hub, start-up |
| `src/BuyTrail.Web` | React, TypeScript, Tailwind, TanStack Query |

How the difficult parts work:

- **Budget.** A change locks the budget row, checks the balance and writes a ledger entry in the same transaction. The database also refuses negative balances. Ledger, audit and payment rows cannot be updated or deleted.
- **Repeats and races.** Submitting, issuing, posting and paying need an `Idempotency-Key`. The same request again returns the first answer; the same key with different content returns 409. Edits carry a row version, so a stale page gets 409 instead of overwriting newer work.
- **Notifications.** Each change saves its message in the same transaction. A Hangfire job delivers it and retries on failure, and a unique key stops duplicates.
- **Sign-in.** Access tokens last 10 minutes and refresh tokens rotate, both in HttpOnly cookies. Reusing an old refresh token ends the session. Changing requests also need a CSRF token.
- **Access.** Every endpoint names the permission it needs, and a test fails if one does not. Queries then filter by department, assignment or supplier, so exports and live messages follow the same limits.

Choices the specification left open are listed in [docs/decisions.md](docs/decisions.md).

## Data model

```mermaid
erDiagram
  Department ||--o{ User : employs
  Department ||--o{ CostCentre : has
  Department ||--o{ BudgetAllocation : receives
  Department ||--o{ ReceivingAssignment : "is served by"
  User ||--o{ ReceivingAssignment : holds
  Category ||--o{ BudgetAllocation : groups
  FiscalYear ||--o{ BudgetAllocation : contains
  BudgetAllocation ||--o{ BudgetLedgerEntry : records

  Supplier ||--o{ SupplierUser : "is represented by"
  User ||--o| SupplierUser : "signs in as"
  Supplier }o--o{ Category : supplies

  User ||--o{ Requisition : requests
  CostCentre ||--o{ Requisition : charges
  BudgetAllocation |o--o{ Requisition : funds
  Requisition ||--|{ RequisitionLine : lists
  Requisition ||--o{ RequisitionSnapshot : "keeps submitted"

  ApprovalInstance ||--|{ ApprovalStep : "runs through"
  ApprovalStep ||--o{ ApprovalDecision : receives

  Requisition ||--o{ Rfq : "is sourced by"
  Rfq ||--|{ RfqLine : lists
  Rfq ||--o{ RfqInvitation : invites
  Supplier ||--o{ RfqInvitation : receives
  Rfq ||--o{ Quotation : collects
  Supplier ||--o{ Quotation : submits
  Quotation ||--|{ QuotationVersion : revises
  QuotationVersion ||--|{ QuotationLine : prices
  Rfq ||--o{ QuotationScore : scores
  Rfq ||--o{ Award : decides
  QuotationVersion ||--o{ Award : wins

  Award ||--o{ PurchaseOrder : becomes
  PurchaseOrder ||--|{ PurchaseOrderVersion : amends
  PurchaseOrderVersion ||--|{ PurchaseOrderLine : lists
  PurchaseOrder ||--o{ GoodsReceipt : "is delivered by"
  GoodsReceipt ||--|{ GoodsReceiptLine : counts
  PurchaseOrder ||--o{ Invoice : "is billed by"
  Invoice ||--|{ InvoiceLine : lists
  Invoice ||--o{ InvoiceMatchResult : checks
  Invoice ||--o{ Payment : "is paid by"

  User ||--o{ UserSession : opens
  UserSession ||--o{ RefreshToken : rotates
  OutboxMessage ||--o{ Notification : delivers
  User ||--o{ Notification : reads
  User ||--o{ IdempotencyRecord : sends
```

`ApprovalInstance` and `Attachment` point to a document by type and ID, because several document types share them. `AuditEvent` does the same and keeps the names as they were, so it has no foreign keys. Money is `decimal(19,4)`, rounded to two decimals at document totals.

## API

All routes start with `/api/v1`. The full contract is in [docs/openapi.json](docs/openapi.json); a running Development copy serves the current one at `/openapi/v1.json`.

| Area | Routes |
| --- | --- |
| Sign-in | `/auth/login`, `/refresh`, `/logout`, `/me`, `/change-password` |
| Requests | `/requisitions`, `/{id}`, `/{id}/submit`, `/cancel`, `/history` |
| Approvals | `/approvals/inbox`, `/{id}/approve`, `/reject`, `/return` |
| Budgets | `/budgets`, `/{id}`, `/{id}/ledger` |
| Sourcing | `/rfqs`, `/{id}/publish`, `/close`, `/evaluate`, `/award`, `/cancel`, `/quotations` |
| Suppliers | `/suppliers`, `/portal/invitations`, `/{rfqId}/quote`, `/decline` |
| Orders | `/purchase-orders`, `/{id}/submit`, `/issue`, `/acknowledge`, `/decline`, `/amend`, `/close`, `/cancel`, `/pdf` |
| Deliveries | `/goods-receipts`, `/{id}/post`, `/reverse` |
| Invoices | `/invoices`, `/{id}/submit`, `/match`, `/resolve-exception` |
| Payments | `/payments`, `/{id}/approve`, `/record` |
| Insight | `/dashboard`, `/reports/*` with CSV export, `/audit-events` |
| Shared | `/attachments`, `/notifications`, `/lookups`, `/admin/*` |

Lists take `page`, `pageSize`, `search`, `sort` and filters. Errors use ProblemDetails with a stable `code`, and field errors where they apply. After changing the API, start it and run `npm run generate:api --prefix src/BuyTrail.Web` to update the TypeScript types.

## Settings

Use environment variables, with `__` between levels.

| Setting | Meaning |
| --- | --- |
| `ConnectionStrings__BuyTrail` | SQL Server connection |
| `Auth__SigningKey` | Random value of at least 32 characters. Required outside Development |
| `AllowedOrigins__0` | Web address allowed to call the API when it is not the API's own |
| `Database__Migrate` | `true` applies migrations at start-up |
| `Bootstrap__AdminEmail`, `Bootstrap__AdminPassword` | Creates the first administrator in an empty database. That person must choose a new password at first sign-in |
| `DataPath` | Folder for attachments. Keep it outside the web root and back it up |
| `TrustForwardedHeaders` | `true` when a proxy you control ends HTTPS |
| `Company__Name` | Name printed on purchase orders |

Outside Development the API refuses to start without a signing key, always uses secure cookies, and redirects to HTTPS. Demo accounts, demo data and the OpenAPI page are off.

## Known limits

- One company, one currency, one budget category per request, and one winning supplier per RFQ.
- Payments are records only. Nothing is sent to a bank, and there is no email.
- Uploaded files are checked by size, type and content signature, not scanned for viruses.
- Run one API instance. SignalR has no shared backplane, so a second instance would miss some live messages. The notification list would still be complete.
- The Compose stack has not been run yet. The tests run on Windows with LocalDB 2019 and in CI on Linux with SQL Server 2022.
- PDF files use QuestPDF under its Community licence. Check that your organisation qualifies before using it commercially.
