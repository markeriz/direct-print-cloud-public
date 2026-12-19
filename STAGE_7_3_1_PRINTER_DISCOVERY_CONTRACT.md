# Stage 7.3.1 - Printer Discovery Contract

## Request

`POST /api/v1/agent/printers/sync` requires HTTPS and `X-Agent-Credential`. The request is an array of discovery items with:

- Stable `systemIdentifier` and `displayName`.
- Availability, default-printer flag, optional driver and connection type.
- Optional color and duplex support indicators.
- Optional paper-size and typed capability arrays.
- Legacy `capabilitiesJson` retained for compatible clients and validated as JSON.

Request size and item fields are bounded and duplicate system identifiers are rejected.

## Ownership and synchronization

The Backend derives Agent and organization ownership exclusively from the authenticated credential. Client-supplied ownership and approval properties are ignored. Discovery upserts are scoped by organization, Agent, and stable system identifier. Repeated synchronization updates the existing row; omitted discoveries are marked unavailable; a later reappearance updates the same discovery. Discovered rows remain distinct from administrator-managed, approved `Printer` entities. Agent discovery cannot approve or reassign a printer.

Typed discovery fields are persisted in migration `20261219010000_Stage731AgentContracts`. Existing `capabilitiesJson` remains available for compatibility.

## Tests and evidence

An HTTP integration test covers authenticated ownership, idempotent update, typed capability persistence, removal, and reappearance, including hostile client-supplied ownership/approval fields. The test compiled but was not executed: MSTest assembly loading was blocked by Application Control (`0x800711C7`), and local PostgreSQL was unavailable.

The integration test and migration-application test compile in Release. Hosted PostgreSQL execution remains pending, so transaction, unique-key, and cross-organization behavior are not yet runtime-accepted.

## Status

The contract and DTO are implemented and documented in `docs/AGENT_API_CONTRACT.md`. PostgreSQL transaction/upsert behavior remains unverified at runtime.
