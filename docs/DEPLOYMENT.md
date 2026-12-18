# Deployment

Local development uses Docker Compose and PostgreSQL.

Set `POSTGRES_PASSWORD` in the environment.

Production deployment must provide:

- `ConnectionStrings__DirectPrintCloud`
- `Jwt__SigningKey`
- `Jwt__Issuer`
- `Jwt__Audience`
- `DocumentStorage__RootPath`

The API must run with HTTPS termination and a private document volume.
Serve the administration UI and API on the same origin: the UI calls `/api/v1`,
and the reverse proxy routes `/api/` to the API. Local Angular development uses
`frontend/admin-web/proxy.conf.json` to forward `/api` to `http://localhost:5288`.

When TLS terminates at a reverse proxy, configure each trusted proxy IP using
`ForwardedHeaders__KnownProxies__0` (and subsequent numeric indexes for
additional proxies). The API honors `X-Forwarded-Proto` only from these known
proxy addresses. Do not trust forwarded headers from arbitrary clients.
Authentication and antiforgery cookies are always Secure outside Development.

The authentication API requires an antiforgery request token for registration,
login, refresh, and logout. The administration UI obtains that token from
`GET /api/v1/auth/csrf`; refresh credentials remain in an HttpOnly cookie and
are revoked server-side on logout. Reuse of a rotated refresh credential
revokes that token family without revoking other sessions for the same user;
refresh and logout operations within a family are serialized in PostgreSQL.
Every JWT-authenticated API request checks that the token's user, token
organization, and membership are still active. If `X-Organization-Id` selects a
different organization, that organization must also have an active membership
for the user and remain active; malformed organization headers fail closed.
Validation database errors do not grant access. Deactivating an applicable
account, membership, or organization rejects subsequent requests, and tokens
issued before deactivation remain invalid after reactivation; the user must log
in again. An in-flight request that passed the check before deactivation may
finish. Agent polling credentials are also rejected while their owning
organization is inactive, and existing enrollment codes cannot be redeemed
after organization deactivation.
The organization-binding migration
intentionally invalidates legacy refresh credentials because those sessions
were not bound to an organization. The deactivation-cutoff migration also
invalidates existing refresh credentials so sessions issued before cutoff
tracking cannot be revived after a later reactivation; all users must sign in
again after that migration.
