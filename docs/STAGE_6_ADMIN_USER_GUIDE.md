# Stage 6 Admin User Guide

## Sign in

Sign in with a registered user. The browser restores its session through the
Backend refresh endpoint; refresh credentials stay in an HttpOnly cookie.
Authentication and antiforgery requests use the same public origin. If a
session expires, is revoked, or the selected organization becomes inaccessible,
sign in again; contact an organization administrator if access remains denied.

## Navigation

Navigation is shown only after the application restores the session and resolves
the current organization's membership role. Owner/Admin controls are hidden
from ordinary members; direct route access is guarded as well. This is a user
experience control, not a security boundary: the Backend authorizes every
request.

## Organization and membership management

The Organization page shows current organization status and permits Owner/Admin
to rename it. The Backend does not provide an organization list or context
switch endpoint, so switching organizations is unavailable.

The Users & Memberships page lists the current organization's members and
supports Owner/Admin adding an existing account as Admin or User, changing an
existing membership's role/status, and deactivating membership. The Backend
does not allow creating an Owner membership through the add endpoint. It does
not create accounts or send invitations; the Backend has no such endpoint.
Membership changes take effect immediately.

## Printers and Agents

Owner/Admin can create, edit supported printer configuration, approve/reject,
enable, or disable printers. Printer active/approval status is distinct from
Agent status. The Backend does not expose a printer availability verdict.

Owner/Admin can enroll, approve/reject, revoke, and rotate Agent credentials.
An enrollment code or rotated credential is displayed once in the current page
memory; deliver it securely and clear it when finished. Do not copy it into
logs, tickets, or URLs. The Backend reports a last-heartbeat timestamp but does
not define an online/offline threshold, so the UI does not claim either state.
Revocation is terminal for that Agent identity; the Backend rejects approval
after revocation, and a replacement-enrollment workflow is not yet available.

## Documents and print jobs

Members can view paginated document and job status, upload validated PDFs, and
delete documents where allowed by Backend state. A delete conflict can mean an
active print job still references the document.

Job history displays Backend events and exact status. `SubmittedToSpooler` is
not confirmation of physical output; `SpoolerCompleted` is not independently
verified paper output. `Unknown` outcomes are not automatically retried. The
current Backend gaps do not support an Admin UI audit listing or job retry
workflow; no such controls are shown.

## Audit logs

Audit Logs remain unavailable until the Backend exposes a paginated listing
contract. The route reports this limitation rather than displaying simulated
data.
