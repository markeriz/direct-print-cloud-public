# DirectPrintCloud

DirectPrintCloud is a private-cloud remote-printing platform. This public-source candidate contains the production Backend API, Angular Admin Web source, and deployment source only.

## Included scope

- ASP.NET Core production API projects
- Angular Admin Web source
- Apache License 2.0
- Docker and Nginx development configuration

## Excluded scope

- Mobile application
- Windows Agent and PDFium/PdfiumPrinter
- Backend test projects
- Browser production bundle and distribution
- Windows installers and APKs
- Private operational, Candidate 5, and Phase 03 evidence

## Architecture

The Backend is organized into API, Application, Contracts, Domain, and Infrastructure projects. The Admin Web application is built with Angular. Docker Compose starts PostgreSQL, the API, Admin Web, and Nginx for local development.

## Technology

- .NET 10
- ASP.NET Core
- Angular 22
- Node.js 26
- npm 11
- PostgreSQL
- Docker Compose

## Repository structure

- `backend/src/` - production Backend projects
- `backend/Directory.Build.props` - shared NuGet lockfile settings
- `frontend/admin-web/` - Admin Web source
- `deployment/` - Docker and local development configuration
- `LICENSE` - Apache License 2.0

## Prerequisites

- .NET 10 SDK
- Node.js 26.15.0
- npm 11.21.3
- Docker Engine or Docker Desktop

## Backend

```bash
dotnet restore backend/src/DirectPrintCloud.Api/DirectPrintCloud.Api.csproj --locked-mode
dotnet build backend/src/DirectPrintCloud.Api/DirectPrintCloud.Api.csproj --configuration Release --no-restore
dotnet publish backend/src/DirectPrintCloud.Api/DirectPrintCloud.Api.csproj --configuration Release --no-restore --output ./artifacts/api
dotnet run --project backend/src/DirectPrintCloud.Api/DirectPrintCloud.Api.csproj
```

The development launch profile uses `http://localhost:5288`.

Backend foundation includes organizations, users, memberships, refresh-token hashing, printers, agents, private PDF documents, print jobs, job events, audit events, agent polling, and PostgreSQL migrations. Backend test projects are included for unit and PostgreSQL integration validation.

Unit tests:

```bash
dotnet test backend/tests/DirectPrintCloud.UnitTests/DirectPrintCloud.UnitTests.csproj --configuration Release
```

PostgreSQL integration tests require a disposable database:

```bash
ConnectionStrings__TestDatabase='Host=localhost;Database=directprintcloud_test;Username=directprintcloud;Password=replace-me' dotnet test backend/tests/DirectPrintCloud.IntegrationTests/DirectPrintCloud.IntegrationTests.csproj --configuration Release
```

Apply migrations only with an explicit database connection:

```bash
dotnet ef database update --project backend/src/DirectPrintCloud.Infrastructure/DirectPrintCloud.Infrastructure.csproj --startup-project backend/src/DirectPrintCloud.Api/DirectPrintCloud.Api.csproj
```

## Admin Web

```bash
cd frontend/admin-web
npm ci
npm start
npm test -- --watch=false
npm run build -- --configuration production
```

Admin Web development runs on `http://localhost:4200`. Browser bundle distribution remains separate and is not approved by this source candidate.

## Docker development

Set a local PostgreSQL password using `deployment/.env.example`:

```bash
cp deployment/.env.example deployment/.env
# Replace the placeholder before starting Compose.
docker compose --env-file deployment/.env.example -f deployment/docker-compose.yml up --build
```

Do not commit `deployment/.env` or real credentials.

The local reverse proxy uses port 8080. Available health endpoints are:

- `/health/live`
- `/health/ready`
- `/health`

Container image publication and production container suitability are not approved.

## Current limitations

Mobile, Android build outputs, Windows Agent, PDFium/PdfiumPrinter, physical printing, browser bundle distribution, and container publication are not included or approved.

## Security

Do not include passwords, tokens, private keys, or private infrastructure details in issues or pull requests. Report security concerns through a private maintainer or security contact established by the project owner.

## License

Licensed under the Apache License 2.0. See `LICENSE`.
