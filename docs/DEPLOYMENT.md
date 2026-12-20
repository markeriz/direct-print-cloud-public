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
Serve the administration UI and API on the same public origin. The production
Angular bundle calls the relative path `/api/v1`; it has no configurable
production API hostname. The web Nginx configuration routes `/api/` and
`/health` to `backend-api:8080`, while the SPA remains at `/`. The backend must
be reachable only on a private container/network interface, not directly from
the public Internet.

Terminate TLS at the public ingress and route that same host to the web Nginx
service. The ingress must overwrite (not append or trust a client-supplied)
`X-Forwarded-Proto` with the actual public scheme. The web Nginx passes that
value to the API. Configure
`ForwardedHeaders__KnownProxies__0` with the literal address of the immediate
trusted proxy seen by the API (the web Nginx container when using
`deployment/nginx/admin.conf`; the outer proxy when it connects directly to the
API). Add further numeric indexes only for additional explicitly trusted
proxies. Do not trust forwarded headers from arbitrary clients. Keep the
backend and web services on a private network and do not publish their
individual ports.

The local Docker Compose topology is development-only: its `reverse-proxy`
routes `/api/` to `backend-api` and `/` to `web-frontend` on one origin at
`http://localhost:8080`. Its API environment is `Development`; do not use that
configuration as a production TLS/authentication deployment. Local Angular
development is separate and uses `frontend/admin-web/proxy.conf.json` to
forward `/api` to `http://localhost:5288`.

Authentication and antiforgery cookies are always Secure outside Development.
The refresh cookie is HttpOnly, SameSite=Strict, and scoped to `/api/v1/auth`;
same-origin routing is required for the browser to send it to the API.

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
