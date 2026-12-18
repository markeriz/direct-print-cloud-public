# Stage 6 Backend API Gaps

## Audit logs

No paginated audit-listing endpoint was found in the Stage 5 source. The Admin Audit Logs page is therefore deferred.

## Dashboard aggregates

No dedicated dashboard aggregate endpoint was found. The Dashboard uses the available printers, agents, jobs, and documents collection endpoints; unavailable collections are distinguished from zero.

## Organization switching

The Backend uses JWT organization context and `X-Organization-Id`, but no dedicated organization-switch endpoint was found.

## Document preview

No safe preview/download contract is used by the current Admin source. Document management remains metadata-oriented until the Backend exposes a secure download contract.
