# Stage 5 Architecture Baseline

## Existing architecture

The repository is a .NET 10 modular monolith:

- `backend/src/DirectPrintCloud.Api`: HTTP API and composition root
- `backend/src/DirectPrintCloud.Application`: application use-case boundaries
- `backend/src/DirectPrintCloud.Contracts`: API DTO contracts
- `backend/src/DirectPrintCloud.Domain`: entities, enums, domain transitions
- `backend/src/DirectPrintCloud.Infrastructure`: EF Core and PostgreSQL persistence

## Implemented foundation

- PostgreSQL EF Core entities and migration
- JWT user authentication
- Refresh token hashing and rotation
- Organization membership authorization
- Printer and Agent APIs
- PDF validation and private filesystem storage
- Print job creation, idempotency, state transitions, and queue model
- Agent heartbeat, claim, lease, event, and document delivery endpoints
- Audit and append-only job events
- Background retention and lease recovery service
- Problem Details, CORS, rate limiting, and health endpoints

## Database design

PostgreSQL is the durable queue and transaction store. Documents are stored in the private filesystem, never in PostgreSQL.

## Security boundaries

- Organization IDs are server-context or membership-checked values
- Agent credentials are SHA-256 hashed
- Refresh tokens are SHA-256 hashed
- Passwords use PBKDF2-SHA256
- Cross-organization access requires active membership
- Agent lease ownership is checked for polling/download/report operations

## Known limits

- Malware scanning is not implemented
- PDF validation verifies structure and basic markers, not a certified scanner
- No Windows print adapter or physical printer submission exists
- PostgreSQL integration tests require a disposable PostgreSQL service
