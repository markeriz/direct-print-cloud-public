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

When TLS terminates at a reverse proxy, configure each trusted proxy IP using
`ForwardedHeaders__KnownProxies__0` (and subsequent numeric indexes for
additional proxies). The API honors `X-Forwarded-Proto` only from these known
proxy addresses. Do not trust forwarded headers from arbitrary clients.
Authentication and antiforgery cookies are always Secure outside Development.
