# ProcureFlow

ProcureFlow runs a company's purchases from the first request to the final payment: request, approval, budget, quotation, award, purchase order, delivery, invoice match and payment. Every amount is checked against a budget ledger, and every step is recorded.

It serves one company with several departments. Amounts are in MYR, times are stored in UTC and shown in Malaysian time. Payments are recorded by hand; no bank transfer or email is sent.

![Finance dashboard with open approvals, spend by month and budget use](docs/screenshots/dashboard.png)

## Run it locally

You need:

- .NET SDK 10.0.4xx (`global.json` picks it)
- Node.js 22.13 or later
- SQL Server LocalDB on Windows, or any SQL Server 2019 or later

If the SDK is installed only for your user, put it first on the path in each new terminal:

```powershell
$env:DOTNET_ROOT = "$HOME\.dotnet"; $env:Path = "$HOME\.dotnet;$env:Path"
```

Start the API. The first start creates the database, applies the migrations and adds demo data, which takes about a minute.

```powershell
dotnet run --project src/ProcureFlow.Api
```

Install the web packages once, then start the web app in a second terminal.

```powershell
npm ci --prefix src/ProcureFlow.Web
```

```powershell
npm run dev --prefix src/ProcureFlow.Web
```

Open <http://localhost:5183>. The sign-in page lists the demo accounts. They share one password, generated on first start and saved in `src/ProcureFlow.Api/App_Data/demo-credentials.json`, which git ignores. Set `Seed__DemoPassword` before the first start to choose it yourself.

To use another SQL Server, set `ConnectionStrings__ProcureFlow`.

### With Docker Compose

Copy `.env.example` to `.env`, fill it in, then run:

```powershell
docker compose up --build
```

Open <http://localhost:8080>. This is a local demo stack with demo accounts, and its ports are open only to your own computer.

> The Compose file has been checked for valid syntax only. The images have not been built or run yet.

## Demo accounts

All staff addresses end in `@procureflow.test`.

| Account | Role | What to look at |
| --- | --- | --- |
| `employee`, `employee.hr`, `employee.ops` | Employee | Own requests |
| `manager`, `manager.hr`, `manager.ops` | Department manager | Approvals for one department |
| `finance` | Finance officer | Budget review, invoice exceptions, payment recording |
| `financemanager` | Finance manager | Payment approval |
| `procurement` | Procurement officer | Suppliers, RFQs, orders |
| `receiving` | Receiving officer | Deliveries |
| `auditor` | Auditor | Audit trail and reports, read only |
| `admin` | Administrator | Users, reference data, approval limits |
| `director` | Department manager for Finance | Approvals for the Finance department |
| `supplier.technova`, `supplier.bytebridge`, `supplier.klcomputing`, `supplier.perdana`, `supplier.ruangkerja`, `supplier.titan`, `supplier.selamat` | Supplier | Own invitations, orders and invoices |

## Demo walkthrough

**See a finished purchase.** Sign in as `finance` and open Budgets, then Information Technology, IT equipment. The department had RM 100,000 and asked for ten laptops estimated at RM 30,000. Three suppliers quoted RM 29,500, RM 28,500 and RM 30,000. The order went to ByteBridge for RM 28,500, arrived as six and then four, and was invoiced and paid. The ledger shows each movement and ends with RM 71,500 available, RM 28,500 spent and nothing reserved or committed.

![Budget ledger for the laptop purchase](docs/screenshots/budget-ledger.png)

**See a blocked invoice.** Still as `finance`, open the invoice for Barcode scanners for picking. The supplier billed 14 units but only 12 were accepted, so it cannot be paid. The only ways forward are a correction, a new match or a rejection.

![Three-way match that blocks an invoice](docs/screenshots/invoice-exception.png)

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

<details>
<summary>More screens</summary>

| | |
| --- | --- |
| ![Approval inbox with budget impact](docs/screenshots/approvals.png) | ![Quotation comparison](docs/screenshots/rfq-comparison.png) |
| ![Purchase order with its trail](docs/screenshots/purchase-order.png) | ![Recording a delivery](docs/screenshots/goods-receipt.png) |
| ![Supplier quotation form](docs/screenshots/supplier-invitation.png) | ![Supplier performance report](docs/screenshots/reports.png) |
| ![Audit trail](docs/screenshots/audit.png) | ![User administration](docs/screenshots/administration.png) |
| ![Request with its approvals](docs/screenshots/requisition.png) | ![Dashboard on a phone](docs/screenshots/phone-dashboard.png) ![Invoice on a phone](docs/screenshots/phone-invoice.png) |

To take them again, start both apps and run `npm run screenshots --prefix tests/E2E`.

</details>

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
| Domain | `dotnet test tests/ProcureFlow.UnitTests` | Money, ledger, status rules, scoring, matching |
| Integration | `dotnet test tests/ProcureFlow.IntegrationTests` | The API against a real SQL Server, including races for the same budget, invoice and payment |
| Web | `npm test --prefix src/ProcureFlow.Web` | Formatting, the API client, dialogs and messages |
| Browser | `npm run build --prefix src/ProcureFlow.Web`, then `npm test --prefix tests/E2E` | Full journeys per role, page widths from 390 to 1440 px, accessibility checks |

Integration tests create and drop their own databases. Set `PROCUREFLOW_TEST_SQL` to use a server other than LocalDB. Browser tests keep theirs in `ProcureFlow_E2E`; set `E2E_CONNECTION` to move it.

`.github/workflows/ci.yml` runs all four suites, a format check, a check that the migrations match the model, and an image build.

## Database and migrations

In Development the API applies migrations when it starts. To do it yourself:

```powershell
dotnet tool restore
```

```powershell
dotnet ef database update --project src/ProcureFlow.Infrastructure --startup-project src/ProcureFlow.Infrastructure
```

Add a migration after changing the model:

```powershell
dotnet ef migrations add YourChange --project src/ProcureFlow.Infrastructure --startup-project src/ProcureFlow.Infrastructure
```

These commands use LocalDB unless `ConnectionStrings__ProcureFlow` is set. Demo data is added only to an empty database, only in Development, and goes through the same services as real use. To start again, drop the database and restart the API:

```powershell
dotnet ef database drop --project src/ProcureFlow.Infrastructure --startup-project src/ProcureFlow.Infrastructure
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
| `src/ProcureFlow.Domain` | Entities and the rules that must always hold: budget balances, status changes, matching, scoring |
| `src/ProcureFlow.Application` | One service per area, permissions, who can see which record, audit and outbox |
| `src/ProcureFlow.Infrastructure` | Database, migrations, Identity, tokens, PDF, file storage, background jobs, demo data |
| `src/ProcureFlow.Api` | Endpoints, middleware, SignalR hub, start-up |
| `src/ProcureFlow.Web` | React, TypeScript, Tailwind, TanStack Query |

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

Lists take `page`, `pageSize`, `search`, `sort` and filters. Errors use ProblemDetails with a stable `code`, and field errors where they apply. After changing the API, start it and run `npm run generate:api --prefix src/ProcureFlow.Web` to update the TypeScript types.

## Settings

Use environment variables, with `__` between levels.

| Setting | Meaning |
| --- | --- |
| `ConnectionStrings__ProcureFlow` | SQL Server connection |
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
- The Compose stack and the CI workflow have not been run yet. Tests so far ran on Windows with LocalDB 2019.
- PDF files use QuestPDF under its Community licence. Check that your organisation qualifies before using it commercially.
