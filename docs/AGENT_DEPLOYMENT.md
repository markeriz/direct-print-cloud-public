# Windows Agent Deployment

## Service

The Stage 7.2 Agent is a Windows-hosted .NET Worker Service. It communicates only with the public
Backend over HTTPS and does not listen on an inbound port.

## Setup

Run `DirectPrintCloud.Agent.Setup` in an interactive elevated machine setup session. Enter the
Backend HTTPS URL and enrollment code when prompted. The setup utility stores only the returned
credential using DPAPI `DataProtectionScope.LocalMachine`.

Enrollment codes are never accepted as command-line arguments and are not written to the utility log.
The setup utility masks console input. Credential writes use a same-directory temporary file,
flush, restrictive ACL verification and atomic replacement.

## Credential recovery

The Worker loads its credential through the machine credential store on restart. Revoked or disabled
credentials receive an Unauthorized identity response and stop operating as an approved Agent.

Credential rotation on startup is opt-in through `Agent:RotateCredentialOnStartup`.
