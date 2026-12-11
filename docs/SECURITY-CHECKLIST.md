# Production security checklist

## Before deployment
- [ ] Replace every sample domain, password, key, webhook secret, and email setting; store production secrets in a secret manager, not committed `.env` files.
- [ ] Enforce HTTPS on the apex, admin host, API host, and tenant wildcard. Confirm wildcard DNS and DNS-01 credentials are narrowly scoped and certificate renewal works.
- [ ] Set `Tenant:RootDomain`, proxy forwarded-header trust, public base URLs, Stripe webhook endpoint/secret, and SMTP TLS settings for the actual environment.
- [ ] Apply EF migrations as an explicit, reviewed deployment step; back up the database first. Do not rely on startup auto-migration.
- [ ] Restrict PostgreSQL to private networking; publish only ports 80/443. Restrict SSH, Docker socket access, and administrative access.
- [ ] Use unique high-entropy database, platform-admin, SMTP, Stripe, and Cloudflare credentials. Disable demo/seed credentials and rotate any exposed secrets.
- [ ] Verify tenant hostname resolution, authorization policies, and cross-tenant tests on the deployed build. Never trust a client-supplied tenant ID.
- [ ] Configure least-privilege roles for platform vs shop administration; review account recovery, lockout, and MFA policy.

## Operations
- [ ] Schedule `scripts/backup-postgres.sh` via systemd timer/cron or a managed scheduler; set `POSTGRES_DB`, `POSTGRES_USER`, `BACKUP_DIR`, and retention.
- [ ] Store backups off-host in encrypted, access-controlled storage. The script gzip-tests, SHA-256 checksums, and prunes local retention; it does not encrypt or upload backups.
- [ ] Perform and document a restore drill regularly. Verify point-in-time recovery requirements and retention against business/legal policy.
- [ ] Monitor `/health/live` and `/health/ready`; alert on readiness failures, disk pressure, backup age, certificate expiry, and repeated auth failures.
- [ ] Persist and protect ASP.NET Data Protection keys and uploaded assets; restrict their access and include them in a recovery plan.
- [ ] Review audit events and log retention. Audit summaries are designed to omit field values/PII; restrict access and export destinations.
- [ ] Patch base images, .NET runtime, PostgreSQL, proxy and dependencies; scan images and dependencies before release.
- [ ] Test rate limits, request-size limits, antiforgery, cookie Secure/HttpOnly/SameSite, security headers, and authorization after proxy changes.

## Incident readiness
- [ ] Maintain an incident contact tree, credential rotation steps, backup restore runbook, and breach notification process.
- [ ] Revoke compromised sessions/tokens and rotate affected secrets; preserve relevant security logs with integrity controls.
- [ ] Review data retention/deletion obligations and ensure audit and backup retention align with applicable privacy requirements.
