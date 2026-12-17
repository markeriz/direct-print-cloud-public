# Authentication

## Browser sessions

Refresh tokens are stored only as cryptographic hashes in PostgreSQL and returned through an HttpOnly, Secure-production, Strict-SameSite refresh cookie. Access tokens expire after 15 minutes.

## Mobile clients

Future mobile clients should use the refresh-token API contract with platform-secure token storage. The current public implementation does not implement an Android client.

## Agent authentication

Agents authenticate with `X-Agent-Credential`. The server stores only a SHA-256 credential hash and rejects inactive, pending, rejected, or revoked agents.
