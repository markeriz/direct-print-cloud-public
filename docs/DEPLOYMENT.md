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
