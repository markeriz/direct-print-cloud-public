# Stage 6 Backend API Gaps

## Audit logs

No paginated audit-listing endpoint was found in the Stage 5 source. The Admin Audit Logs page is therefore deferred.

## Dashboard aggregates

No dedicated dashboard aggregate endpoint was found. The Dashboard uses the available printers, agents, jobs, and documents collection endpoints; unavailable collections are distinguished from zero.

## Organization switching

The authentication response binds the session to one organization and the API
supports a selected organization header only when the user has an active
membership there. There is no endpoint to list the signed-in user's
organizations or safely switch the refresh-session organization. The Admin
Web therefore shows the current organization only and does not fabricate a
switcher.

## Invitations and account creation

The member-create endpoint adds an already registered user by email. There is
no invitation-delivery or organization-scoped account-creation endpoint.

## Agent and printer availability

Agent DTOs provide a last-heartbeat timestamp without a Backend-defined
online/offline threshold. Printer DTOs provide active/approval status but no
availability state. The Admin Web presents only those source fields.

## Revoked Agent recovery

A revoked Agent cannot be approved again; approval returns a conflict and
preserves the revoked state. There is no operation to safely replace or
re-enroll that machine while invalidating the old Agent identity. Recovery
requires an explicit Backend lifecycle contract rather than reactivating old
credentials.

## Document preview

No safe preview/download contract is used by the current Admin source. Document management remains metadata-oriented until the Backend exposes a secure download contract.

## Print-job operations

The Backend exposes listing, detail, events, and cancellation subject to
current state, but no retry operation. The Admin Web does not add retry or
cancellation controls. A `SubmittedToSpooler` or `SpoolerCompleted` state is
not independent proof of physical output; ambiguous `Unknown` outcomes must
not be automatically retried.
