# Run Grocery SaaS on macOS (local development)

This guide runs the whole app with Docker Compose and a local PostgreSQL database. **It does not connect to a live/production database.** Docker builds the .NET apps, so you do not need to install the .NET SDK unless you want to build or run tests directly on your Mac.

## 1. Install Docker Desktop

1. Install Docker Desktop for Mac from Docker's official download page. Choose Apple Silicon or Intel to match your Mac.
2. Open Docker Desktop and wait until it says Docker is running.
3. In Terminal, verify the CLI is available:

   ```bash
   docker --version
   docker compose version
   ```

## 2. Put the project on your Mac

Open Terminal in the project directory. If you downloaded the project, `cd` to the folder containing `docker-compose.yml` and `src/`. For example:

```bash
cd /path/to/grocery-saas
```

If you need a copy of the workspace project, download/export it from the workspace first; this guide assumes the project files are already on your Mac.

## 3. Create local settings

From the repository root:

```bash
cp .env.example .env
```

Open `.env` in a text editor and change `SUPERADMIN_EMAIL`, `SUPERADMIN_PASSWORD`, and `POSTGRES_PASSWORD` to unique values for local use. The SuperAdmin password must satisfy the app's password policy: at least 12 characters, with uppercase, lowercase, number, and special character. Keep `.env` private; never commit it or reuse these local credentials in production.

The sample `.env` configures local PostgreSQL and Stripe test placeholders. You can leave Stripe values blank if you are only exploring the store/admin screens.

## 4. Build and start the local stack

From the repository root:

```bash
docker compose up -d --build
```

The first build may take a few minutes. The API applies the committed migrations to the **local Compose database** and seeds the Starter plan, roles, and the SuperAdmin from `.env`.

Check status and startup logs:

```bash
docker compose ps
docker compose logs -f api
```

Wait for the API and PostgreSQL containers to become healthy/started. Stop following logs with `Ctrl-C`; this does not stop the containers.

## 5. Sign in to Super Admin

Open:

- Sign-in: <http://admin.localhost:8081/auth/login>
- Portal: <http://admin.localhost:8081>

Use the `SUPERADMIN_EMAIL` and `SUPERADMIN_PASSWORD` values from `.env`. On the first run, Super Admin creates a store and enters its name, subdomain, plan, and initial shopkeeper email.

## 6. Accept the ShopAdmin invitation

1. Open MailHog at <http://localhost:8025>.
2. Open the shopkeeper invitation email and follow its setup link. Set the ShopAdmin password on the invitation page.
3. Sign in at `http://<your-store-subdomain>.localhost:8082/auth/login`.

For example, a store with subdomain `freshmart` uses `http://freshmart.localhost:8082/auth/login`. Use the exact subdomain you created; a 404 usually means the store does not exist or the slug differs.

## 7. Try the Storefront and Delivery login

- Storefront: `http://<your-store-subdomain>.localhost:8083`
- Customer registration: `http://<your-store-subdomain>.localhost:8083/account/register`
- Delivery-person sign-in: `http://<your-store-subdomain>.localhost:8083/delivery/login`

Create a delivery person in Shop Admin's **Delivery team** area first. ShopStaff is a defined role, but this app currently has no ShopStaff account-creation/login workflow exposed in the UI.

## 8. Stop or reset the app

Stop containers and preserve the local database:

```bash
docker compose down
```

Start again later with `docker compose up -d`.

To erase the local database and all named-volume data (destructive; you will need to set up the store again):

```bash
docker compose down -v
```

## Troubleshooting

- **A port is already in use:** check ports 5432, 8025, 8080, 8081, 8082, and 8083. Stop the conflicting app or change the host-side port mapping in `docker-compose.yml`.
- **A page says the store was not found:** create the store in Super Admin first and use its exact subdomain.
- **The invite email is missing:** inspect MailHog at `http://localhost:8025` and check `docker compose logs -f superadmin`.
- **Login fails after changing `.env`:** an existing local database keeps its existing SuperAdmin password; changing the seed variable does not reset an existing account. For a disposable local environment, `docker compose down -v` resets it, but deletes the database.
- **Inspect errors:** run `docker compose logs --tail=200 api shopadmin storefront superadmin postgres`.

## Optional: run build/tests on macOS without containers

Install the .NET 10 SDK, then from the repository root run:

```bash
dotnet restore GrocerySaaS.sln
dotnet build GrocerySaaS.sln
dotnet test GrocerySaaS.sln
```

For the complete app, Docker Compose is still the simplest route because it supplies PostgreSQL and MailHog.
