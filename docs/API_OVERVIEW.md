# API Overview

All public API routes use `/api/v1`.

Authentication:

- `/api/v1/auth/register`
- `/api/v1/auth/login`
- `/api/v1/auth/refresh`
- `/api/v1/auth/logout`
- `/api/v1/auth/me`

Organization:

- `/api/v1/organizations/current`
- `/api/v1/organizations/current/members`

Printer:

- `/api/v1/printers`

Agent:

- `/api/v1/agents`
- `/api/v1/agent/heartbeat`
- `/api/v1/agent/jobs/claim`

Documents and jobs:

- `/api/v1/documents`
- `/api/v1/print-jobs`

Health:

- `/health/live`
- `/health/ready`
