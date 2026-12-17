# Print Job State Machine

Initial state:

`QUEUED`

Normal states:

`QUEUED -> CLAIMED -> DOWNLOADING -> PREPARED -> SUBMITTING -> SUBMITTED_TO_SPOOLER -> SPOOLER_COMPLETED`

Terminal and recovery states:

`FAILED`, `CANCELLED`, `EXPIRED`, `UNKNOWN`

Cancellation is rejected from `SUBMITTING`, `SUBMITTED_TO_SPOOLER`, and terminal states.

Physical exactly-once printing is not claimed.
