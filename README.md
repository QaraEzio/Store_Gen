# Grocery SaaS — Phases 1–7

This repository contains the shared PostgreSQL/Identity foundation, the **Super Admin portal**, the **Shopkeeper Admin portal**, and a tenant-themed **Customer Storefront**. Phases 5–7 include the mobile-first customer website, tenant catalog/search/filter/sort, customer accounts, persistent carts, addresses, Cash-on-Delivery and Stripe Checkout, tenant-scoped promotions, order fulfillment/status history, assigned-driver mobile actions, customer tracking, confirm/cancel inventory accounting, order emails, and PDF invoices.

**Runtime:** .NET 10 LTS, EF Core 10, PostgreSQL 16, Blazor Web Apps with Interactive Server, Tailwind CSS 3.4.17, Stripe Checkout REST API, MailKit SMTP. Storefront data access and checkout run server-side; the browser never connects directly to the database or receives Stripe secret keys.

## New project structure

```text
src/GrocerySaaS.SuperAdmin/
  Program.cs
  GrocerySaaS.SuperAdmin.csproj
  Dockerfile
  appsettings.json
  package.json / package-lock.json / tailwind.config.js
  Components/
    App.razor, Routes.razor, _Imports.razor
    Layout/MainLayout.razor
    Pages/Dashboard.razor
    Pages/Stores.razor
    Pages/StoreForm.razor
    Pages/Plans.razor
    Pages/StoreInvitations.razor
    Shared/RedirectToLogin.razor, StatCard.razor, FeatureTag.razor
  Pages/Auth/Login.cshtml(.cs), Logout.cshtml(.cs)
  Pages/Invites/Accept.cshtml(.cs)
  Services/
    StoreService.cs, PlanService.cs, DashboardService.cs
    InvitationAdminService.cs, InviteAcceptanceService.cs
    LogoStorage.cs, MailKitPlatformEmailSender.cs
    PortalDbContextFactory.cs, PortalModels.cs
  wwwroot/css/tailwind.input.css, wwwroot/css/app.css
  wwwroot/favicon.svg

src/GrocerySaaS.ShopAdmin/
  Program.cs, TenantResolutionMiddleware.cs, GrocerySaaS.ShopAdmin.csproj, Dockerfile
  Components/App.razor, Routes.razor, Layout/AdminLayout.razor
  Components/Pages/Dashboard.razor, Categories.razor, CategoryEdit.razor
  Components/Pages/Products.razor, ProductEdit.razor, Inventory.razor, Settings.razor
  Components/Pages/DeliveryMen.razor, DeliveryManEdit.razor
  Components/Pages/DeliveryAreas.razor, DeliveryAreaEdit.razor, Customers.razor
  Pages/Auth/Login.cshtml(.cs), Logout.cshtml(.cs)
  Services/ShopAdminService.cs, StoreImageStorage.cs
  Services/TenantDbContextFactory.cs, StoreThemeState.cs, ShopModels.cs
src/GrocerySaaS.Api/Management/AdminManagementEndpoints.cs

src/GrocerySaaS.Storefront/
  Program.cs, StorefrontTenantResolutionMiddleware.cs, StorefrontCircuitHandler.cs
  Components/App.razor, Routes.razor, Layout/MainLayout.razor
  Components/Pages/Home.razor, ProductCatalog.razor, ProductDetail.razor
  Components/Pages/Cart.razor, AddressBook.razor, Checkout.razor, OrderConfirmation.razor
  Pages/Account/Login.cshtml(.cs), Register.cshtml(.cs), Logout.cshtml(.cs)
  wwwroot/app.css, wwwroot/images/market-hero.jpg
  Dockerfile

src/GrocerySaaS.Infrastructure/Storefront/CustomerStorefrontService.cs
src/GrocerySaaS.Domain/Orders/
  CustomerAddress.cs, CustomerCart.cs, CustomerOrderItem.cs

tests/GrocerySaaS.Tests/
  ShopAdminEndpointAuthorizationTests.cs
  StoreManagementServiceTests.cs, StoreManagementTenantIsolationTests.cs
  CustomerStorefrontServiceTests.cs
```

The ShopAdmin service uses short-lived EF contexts; one shared service layer checks tenant context and plan limits, while global filters, write guards and composite tenant-aware foreign keys are enforced by the persistence layer.

There are five committed migrations:

- `20261209035055_InitialPlatformSchema`
- `20261209040856_AddStoreBranding`
- `20261209044415_Phase3ShopkeeperCatalog`
- `20261209050133_Phase4DeliveryAndCustomerManagement`
- `20261209051400_Phase5CustomerShopping`

The second adds tenant logo path, primary/secondary colors, currency, and contact fields. The third adds categories with parent hierarchy and sort order, product discounts/unit/description/low-stock fields, product images, and auditable inventory movement rows with tenant-composite foreign keys. The fourth adds tenant-scoped delivery areas and customer order history. The fifth adds customer addresses, persistent carts and cart lines, order line snapshots, COD payment/address snapshots, and a composite-tenant order/cart relationship. Phase 6 adds delivery assignment, order status history, inventory lifecycle flags, and failure details. Phase 7 adds coupon redemption, payment attempt/webhook ledgers, and email/invoice workflows. Migrations are checked into source but have not been applied to PostgreSQL in this environment.

## Security/design choices

- Sign-in is a normal Razor Pages POST so Identity can set its HTTP-only auth cookie during the HTTP response. The page has antiforgery protection and an IP-based rate limit; the account must be in the `SuperAdmin` role.
- Store/plan/invite pages require the server-side `PlatformSuperAdmin` authorization policy. Writes happen in server-side services using short-lived EF contexts.
- Invite tokens contain 256 bits of cryptographically random data. Only a SHA-256 digest is stored. A resend cancels old pending links and issues a new token; a token can be claimed once and expires after 48 hours. The password is hashed by ASP.NET Core Identity, and acceptance creates a tenant-scoped `ShopAdmin` account inside a database transaction.
- Logo uploads in Super Admin are limited to 2 MB; Shop Admin category/product/logo images are limited to 5 MB each, with at most 8 images per product. Both use PNG/JPEG/WebP signature checks, reject SVG, use generated tenant-scoped filenames, and never use a client filename as a path. Super Admin logos are stored in `portal_uploads`; Storefront mounts that volume read-only and serves the files at `/uploads/tenant-logos/`.
- Shop Admin and Customer Storefront resolve an active tenant from exactly one subdomain before authentication. Customer login/register only accepts/creates tenant-scoped `Customer` accounts; sign-in tickets carry a tenant claim, and a circuit handler restores tenant scope in interactive Server circuits. Login and registration use antiforgery-protected Razor Pages and IP-based rate limits.
- Customer carts are tenant- and user-scoped in the database for signed-in customers. Addresses are owned by their customer and must select an active delivery area. Checkout re-reads current prices/stock, enforces the area minimum, writes COD order and item/address snapshots, decrements stock and records sale movements atomically in a serializable transaction.
- Category, product, product-image, and inventory queries use tenant query filters. Writes assign tenant IDs from the request context. Composite tenant-aware foreign keys prevent cross-store category, image, and inventory relations.
- Product creation checks active product count against the current plan inside a serializable transaction. Stock edits happen only through transactional inventory movements, and negative stock is rejected. The initial stock entered at creation is recorded as an opening movement.
- Shopkeeper brand colors are validated six-digit hex values and exposed through CSS custom properties, so the authenticated admin shell recolors when store settings are saved.
- ASP.NET Core Data Protection keys persist in the `portal_keys`, `shop_keys`, and `customer_keys` volumes so auth cookies survive container restarts. The local volumes are not encrypted; production should protect the key ring with a certificate or managed key service.
- Tailwind CSS is compiled into `wwwroot/css/app.css`; no CDN is required.

**Technical scope:** this portal is a server-side Blazor Backend-for-Frontend. It shares the EF Core context and PostgreSQL database with the API, while keeping all database access on the server. The API remains responsible for applying migrations and seeding the platform roles/SuperAdmin at startup. The portal does not add a browser-facing database or trust hidden buttons as authorization.

## Start the full local stack

Install .NET 10 SDK, Node.js 20+, npm, and Docker Compose. Run in the project root:

```bash
cp .env.example .env                  # PowerShell: Copy-Item .env.example .env
# Change the sample database and SuperAdmin passwords in .env.
docker compose up --build -d
docker compose ps
docker compose logs -f api
docker compose logs -f superadmin
docker compose logs -f storefront
```

Compose starts PostgreSQL, the API, both admin portals, the Customer Storefront, and MailHog for development email. The API applies all committed EF migrations and seeds the Starter plan, five roles, and the SuperAdmin configured in `.env`. **The sample credentials are local-only. Never deploy them.**

URLs:

- Super Admin portal: `http://admin.localhost:8081`
- Sign in: `http://admin.localhost:8081/auth/login`
- MailHog inbox: `http://localhost:8025`
- Shopkeeper Admin for a store: `http://<subdomain>.localhost:8082` (for example, `http://freshmart.localhost:8082`)
- Customer Storefront for a store: `http://<subdomain>.localhost:8083` (for example, `http://freshmart.localhost:8083`)
- API health: `http://localhost:8080/health`

Use `SUPERADMIN_EMAIL` and `SUPERADMIN_PASSWORD` from `.env` to sign in. MailHog captures development mail; it does not deliver to a real inbox.

Stop containers: `docker compose down`. Erase the local database and uploaded logos too (destructive): `docker compose down -v`.

## Walk through Phase 2

1. Sign in to the portal with the seeded SuperAdmin.
2. Open **Plans** to review the seeded Starter tier or create another tier. Each plan controls product/delivery limits, monthly price, and feature switches.
3. Choose **Create store**. Enter a name, an available slug, plan, contact details, currency, logo, and colors. Use **Check availability** before saving. A new store requires a shopkeeper email; after the store is created, the portal creates and emails a one-time invite.
4. The store list supports search and paging. Use **Suspend** or **Reactivate** to toggle tenant availability, **Edit** to update brand details/plan, and **Invite** to review invitation status, resend, or cancel.
5. Open the link in MailHog. The public `/accept-invite` page verifies the token, shows the store and invitee, and lets the shopkeeper set and confirm a password. After success, it links to that store’s Shopkeeper Admin login; the invite is no longer usable.
6. Uploaded logos are written to the `portal_uploads` Docker volume, not to an arbitrary client path. The Storefront mounts this same volume read-only and serves it through the saved `/uploads/tenant-logos/...` URL.

A suspended tenant is rejected by the API and Shopkeeper Admin subdomain resolvers. Invitation acceptance also refuses suspended stores.

## Walk through Phase 3

1. Create a store in Super Admin and invite the shopkeeper. Open the email in MailHog and complete the password setup.
2. Use the tenant login link (or `http://<subdomain>.localhost:8082/auth/login`) and sign in with that invitation email and password. A ShopAdmin account for one tenant cannot access another tenant’s portal, even if an auth cookie is replayed across hosts.
3. The dashboard summarizes product and category counts, low-stock/out-of-stock products, and the active plan’s product allowance.
4. Create top-level categories and one-level sub-categories. Set sort order and upload an optional image. Categories in use by products or with children can’t be removed until those links are cleared.
5. Add products with a unique store SKU, optional category, unit, list/discount price, up to 8 PNG/JPEG/WebP images, opening stock, and a low-stock threshold. Product stock is changed only on Inventory so each change is logged.
6. Record a restock (positive), sale (negative) or signed adjustment. The service rejects zero changes and any movement that would make stock negative; the stock update and audit row commit together.
7. Change the store name, colors, currency, contact details, or logo in Store settings. The admin shell updates its CSS variables immediately after save. Product creation is stopped at the active plan’s `MaxProducts` limit.

For local host routing, the tenant slug must already exist and be active; with Compose, `*.localhost` resolves to the Shopkeeper Admin port. For a deployed environment, route `*.yourbrand.com` to the ShopAdmin service and set `Tenant:RootDomain` to your actual root domain.

## Walk through Phase 4

1. Sign in to Shopkeeper Admin on a store subdomain. The **Delivery team**, **Delivery areas**, and **Customers** screens are tenant-scoped and only accessible to authenticated ShopAdmins.
2. Add an area with a delivery fee, minimum order amount, active state, and display order. Delivery profiles may optionally be assigned to an active area in the same tenant.
3. Add a delivery profile with a unique store email, name, phone, and optional area. Set a strong initial password (12+ characters with the configured complexity); only the Identity hash is stored. Drivers sign in at `/delivery/login`. Active profiles are capped at the plan's `MaxDeliveryMen` limit. Deactivation frees a seat; reactivation checks capacity again.
4. Search customers by name, email, or phone. Review order count, lifetime spend, latest order, and the order-history details; block and unblock a customer to change the account's active state.
5. The API exposes matching `/api/admin` routes. The `ShopAdminOnly` policy is enforced on the server and checks both the ShopAdmin role and current tenant claim; hiding controls in the UI is not the security boundary. `DeliveryMan` and `Customer` requests receive 403 for every management endpoint group.

The customer order-history feature provides a management view; checkout is delivered in Phase 5 and driver dispatch/status workflow is delivered in Phase 6. Tenant query filters and tenant IDs assigned on save protect store-owned area/order data.

## Walk through Phase 5

1. Create an active store in Super Admin, then add and publish categories/products in Shopkeeper Admin. Set the brand colors/currency and add active delivery areas with fees and minimums. Super Admin logos are served from the shared read-only `portal_uploads` volume; product/category images uploaded by ShopAdmin use the separate read-only `shop_uploads` volume.
2. Open `http://<subdomain>.localhost:8083`. The storefront resolves the store from its subdomain and renders tenant brand colors, name/logo, product catalog, and currency. Browse departments, search by product name/description/SKU, filter by category and price range, and sort by featured, newest, price, or name.
3. Add products to the bag. Anonymous bags are held in the current browser circuit; when the visitor signs in from checkout, the bag is carried back and merged. For signed-in customers, the cart and quantities are saved in PostgreSQL per customer and store, and survive new sessions.
4. Register with an email and a strong password or sign in to an existing Customer account. The account page lets a customer save, edit, set a default, and remove addresses; each address chooses a currently active delivery area.
5. At checkout, select a saved address. The server recalculates catalog prices/stock, checks the delivery area's minimum, applies its fee, and places a **Cash on Delivery** order with address/item snapshots; the bag is cleared atomically. Stock is deducted only when Shop Admin confirms the order. The confirmation page shows the order number, items, delivery address, and total due on delivery.

The Storefront's default Development configuration now uses the same PostgreSQL database as Super Admin and Shopkeeper Admin, so tenant branding and other settings saved in Super Admin are visible in the customer store. Start PostgreSQL and apply the migrations first (the simplest route is the Docker Compose setup above), then the Storefront can also be run directly. Development maps `Storefront:TenantLogoDirectory` to the Super Admin project's local upload folder; Compose sets it to `/app/tenant-logos` and mounts `portal_uploads` there read-only:

```bash
cd src/GrocerySaaS.Storefront
dotnet run --urls http://0.0.0.0:8080
```

Open `http://<subdomain>.localhost:8080` for the edited tenant. In the default shared-database Development setup, a request to the root preview host uses `Storefront:DefaultSubdomain` (default `freshmarket`); in demo mode it uses `Storefront:DemoSubdomain`. Reload the store page after changing branding in Super Admin to fetch the latest colors. For an offline UI-only preview, opt into the isolated SQLite demo with `Storefront__DemoMode=true` (`$env:Storefront__DemoMode = "true"` in PowerShell); that demo database intentionally does not receive changes made by Super Admin. Demo mode is development-only and must not be used in production.

## Tailwind development

The compiled `wwwroot/css/app.css` is committed, so Docker and normal runs do not need Node. When changing portal markup/styles:

```bash
cd src/GrocerySaaS.SuperAdmin
npm ci
npm run css:build
# For active design work: npm run css:watch
```

## Migrations and tests

The API automatically applies migrations at startup in this learning environment. To apply them manually, install the EF CLI and use the API as the startup project:

```bash
dotnet tool install --global dotnet-ef --version 10.0.16
dotnet ef migrations list --project src/GrocerySaaS.Infrastructure --startup-project src/GrocerySaaS.Api
dotnet ef database update --project src/GrocerySaaS.Infrastructure --startup-project src/GrocerySaaS.Api
```

For future model updates, create and review a new migration before running `database update`:

```bash
dotnet ef migrations add DescribeYourChange --project src/GrocerySaaS.Infrastructure --startup-project src/GrocerySaaS.Api --output-dir Persistence/Migrations
```

Run the tests without Docker:

```bash
dotnet restore GrocerySaaS.sln
dotnet build GrocerySaaS.sln
dotnet test GrocerySaaS.sln
```

The SQLite and TestServer suite covers tenant query/write isolation, checkout and order ownership, status transitions/history, confirm/cancel inventory accounting, delivery assignment and own-order access, coupon dates/limits, Stripe Checkout session and signed webhook/idempotency, payment records, PDF invoice generation, authorization, and other management/storefront services. Latest Phase 7 verification: solution build succeeded with 0 warnings/errors; all 24 tests passed; EF reports no pending model changes after the Phase 7 migration. Docker was unavailable and PostgreSQL was unreachable in the authoring environment, so Compose startup, live Stripe checkout/webhook delivery, SMTP delivery, and applying migrations to PostgreSQL remain unverified.

## Current boundaries

Phases 5–7 provide tenant customer registration, login, cart/address management, Cash-on-Delivery and Stripe card payments, coupons, order status tracking, driver delivery actions, order email, and PDF invoices. Stripe is the sole online payment provider in this phase; checkout runs on Stripe-hosted pages, and signed webhooks update tenant-scoped payment records. The order workflow deducts inventory on confirmation and restores it if cancelled. Customer email verification/password-reset messaging and refunds are not included. Coupon usage counts orders placed with the coupon (except an initial Stripe session that fails to start, which releases the reservation). Guest bags last for the active browser circuit; only signed-in carts persist across sessions. Demo mode is local-only and uses SQLite; production and Compose use PostgreSQL. Uploaded raster images are on a shared persistent Docker volume; production should switch to object storage and protect Data Protection keys with a certificate or managed key service. Before production, replace MailHog with a TLS-protected SMTP provider, set real HTTPS public base URLs, provision secrets outside `.env`, and configure a trusted reverse proxy/TLS certificate.

## Walk through Phase 6: fulfillment and delivery

1. In Shopkeeper Admin, open **Orders**. Search/filter the tenant's order queue and open an order to inspect customer/address snapshots, line items, payment total, and persistent timeline.
2. Confirm an order to deduct item quantities from current stock. Each committed stock movement is recorded as an inventory audit row. Orders with insufficient current stock cannot be confirmed. Cancelled orders restore their quantities once, also with cancellation audit movements.
3. Progress valid orders through Confirmed → Preparing → Ready for pickup. Assign an active delivery person before Ready for pickup. Status and assignment events record timestamp, actor, role, and optional note.
4. Delivery team members sign in on the store's customer-site origin at `/delivery/login`. `/delivery` is a mobile-first workspace that only queries orders assigned to the authenticated driver. The driver can mark an order **Picked Up**, then **Delivered**, or **Failed**; Failed requires a 5–500 character reason. The service enforces driver ownership again at read and write time.
5. Customers can open **Track your order** from their order confirmation page. The tenant/customer-scoped timeline shows the recorded order status changes and delivery-person assignment events. Direct access to another customer's order is not allowed.

Migration `20261209062127_Phase6OrderWorkflow` creates the tenant-filtered status-history table and assignment/failure/inventory fields, backfills a current-status history event for existing orders, and adds queue indexes. Apply migrations before deploying the updated applications.

## Walk through Phase 7: payments, coupons, email, and invoices

1. **Select a payment method at checkout.** Cash on Delivery remains available. Card payments create a tenant-owned order and pending payment attempt, then redirect the shopper to Stripe Checkout. The application sends the server-calculated order amount/currency and only metadata to Stripe; it never handles or stores card numbers.
2. **Configure Stripe test mode.** Put `STRIPE_SECRET_KEY=sk_test_...` in `.env`. For local webhook testing, run `stripe listen --forward-to http://localhost:8080/api/payments/stripe/webhook`, copy its `whsec_...` signing secret to `STRIPE_WEBHOOK_SECRET`, and restart Compose. Use a Stripe test card such as `4242 4242 4242 4242` with a future expiry and any CVC. In production, configure one Stripe webhook endpoint on the platform API host at `https://admin.<your-domain>/api/payments/stripe/webhook` for `checkout.session.completed`, `checkout.session.async_payment_succeeded`, `checkout.session.async_payment_failed`, and `checkout.session.expired`. Signature, timestamp, tenant metadata, session ID, order amount, and currency are checked; event IDs are persisted for idempotency.
3. **Create promotions.** Shop Admin → **Coupons** accepts normalized codes, percent or fixed discounts, start/end timestamps, optional usage caps, and activation. Customers can preview a code at checkout; the server revalidates its tenant, active date window, remaining uses, and discount at order creation. Discounts apply to merchandise subtotal (not delivery), cannot exceed subtotal, and are stored on the order/payment snapshot.
4. **Order emails and invoices.** The order email includes the attached PDF invoice for COD orders and successful Stripe payments. Status changes send a customer update. Customers can download an invoice from order confirmation or tracking; the route checks authenticated customer ownership. SMTP is configured with `Email:Smtp` settings; Compose points all order mail to MailHog at `http://localhost:8025` for local inspection. Set a TLS-enabled SMTP provider for production.

Stripe settings are `Stripe:SecretKey`, `Stripe:WebhookSecret`, and optional `Stripe:WebhookToleranceSeconds`. The secret key is consumed only by server-side services. The Phase 7 migration is `20261209064521_Phase7PaymentsAndPromotions`; it backfills payment records for existing orders and defaults their payment status to Pending. Apply the migration before deploying these binaries. Stripe live-mode credentials, production webhook registration, SMTP credentials, and the PostgreSQL migration must be configured and tested in the deployment environment.

## Phase 8: reporting, audit, operations and deployment

- Shop Admin → **Reports** provides daily sales, top products, and delivery status/average delivered-time summaries for a selectable date range. Weekly and monthly sales grouping is also available at `/reports/sales.xlsx?period=week` or `period=month`; defaults cover the last 30 days. Export routes require ShopAdmin authorization and tenant resolution. Excel downloads are `.xlsx`; sales and delivery summaries have printable PDF downloads.
- Shop Admin → **Audit log** lists the latest 200 tenant-local events (up to 500 through the authorized `/audit` endpoint). Tenant-owned EF mutations append a value-free event with actor identity when available; no changed field values or customer PII are copied into the audit summary. The event actor can be `System` for non-interactive/background operations.
- `/health/live` is a liveness probe; `/health/ready` checks PostgreSQL connectivity in each app. `/health` redirects to readiness for compatibility. Configure load balancers to use the exact live/ready probes.
- `scripts/backup-postgres.sh` performs a compressed, gzip-validated `pg_dump`, writes a SHA-256 sidecar, prevents overlapping runs, and removes local files beyond `RETENTION_DAYS`. Example: `POSTGRES_DB=grocery_saas POSTGRES_USER=grocery BACKUP_DIR=/srv/backups ./scripts/backup-postgres.sh`. Schedule it, copy backups to encrypted off-host storage, and practice restores; it does not encrypt/upload files itself.
- For production use `docker compose --env-file .env -f docker-compose.production.yml up -d --build`. This file keeps PostgreSQL private and puts Traefik on the public edge. It expects Cloudflare DNS-01 credentials and issues apex plus wildcard TLS certificates. Create wildcard and apex DNS records to the ingress host, use the least-privilege `CF_DNS_API_TOKEN`, and set every required variable documented by the Compose file. The included `deploy/nginx/nginx.conf` is an alternative reverse-proxy template for an externally managed wildcard certificate; replace `yourbrand.com` and mount certificate/key files. The wildcard tenant host routes to Shop Admin, `admin.` to Super Admin, `api.` to API, and apex to Storefront. Validate your DNS/application hostname plan before enabling production traffic.
- Run `dotnet ef database update --project src/GrocerySaaS.Infrastructure --startup-project src/GrocerySaaS.Api` as a controlled release step after taking a backup. Phase 8 migration `20261209080000_Phase8AuditLog` adds the tenant audit table. This authoring environment did not have the .NET SDK available for post-change build/test validation, and no database migration was applied.
- Review [`docs/SECURITY-CHECKLIST.md`](docs/SECURITY-CHECKLIST.md) before launch. Production deployment, DNS-01 issuance, SMTP, backup scheduling/restore, and PostgreSQL migration require environment-specific verification.


## Connecting to a managed/live PostgreSQL database

The production Compose file accepts the provider's PostgreSQL ADO.NET connection string through `DATABASE_CONNECTION_STRING`; it no longer assumes `Host=postgres`. Keep it in a deployment secret or an uncommitted `.env` file, never commit it or paste it into chat. Example shape only:

```dotenv
DATABASE_CONNECTION_STRING='Host=<provider-host>;Port=5432;Database=<database>;Username=<user>;Password=<secret>;SSL Mode=VerifyFull'
```

Use the exact connection string and TLS/CA options supplied by your database provider. Allow inbound PostgreSQL only from the app host/network (not `0.0.0.0/0`), enforce TLS, and ensure the app host can resolve/reach the database. Set `SUPERADMIN_EMAIL` and `SUPERADMIN_PASSWORD` as deployment secrets too; API startup uses them to ensure the platform administrator exists.

For a hosted database, deploy with `docker compose --env-file .env -f docker-compose.production.yml up -d --build`. The bundled Postgres service is disabled by default in that file; it is only for an explicitly enabled local database profile. Before pointing any environment at a live database, take a tested backup and review the migration. Production sets `Database:ApplyMigrations=false`, so apply EF migrations as a controlled release step with the same connection string before app rollout:

```bash
# Run from the repository root; inject the connection string through the shell/deployment secret.
set -a
. ./.env
set +a
ConnectionStrings__Default="$DATABASE_CONNECTION_STRING" dotnet ef database update --project src/GrocerySaaS.Infrastructure --startup-project src/GrocerySaaS.Api
```

Development Compose defaults to its bundled PostgreSQL and applies migrations at startup. If you override it with a remote `DATABASE_CONNECTION_STRING`, set `APPLY_DATABASE_MIGRATIONS=false` and migrate manually after review. Do not use a production database from a developer machine unless your organization explicitly approves and network access is restricted.
