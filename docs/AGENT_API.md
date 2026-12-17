# Agent API

Agents initiate all communication.

Required header:

`X-Agent-Credential: <credential>`

Job claim:

`POST /api/v1/agent/jobs/claim`

The response includes a job ID, lease ID, expiry, printer, document ID, and bounded print options.

Lease-owned operations require `X-Lease-Id`. Event operations require a correlation ID.
