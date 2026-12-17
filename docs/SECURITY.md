# Security

- HTTPS is required in production.
- Refresh and agent credentials are cryptographically hashed.
- Passwords use PBKDF2-SHA256.
- Organization resources require active membership.
- CORS is strict and credentialed origins are allowlisted.
- PDF validation is structural, not malware scanning.
- No shell commands are accepted or executed.
- No public document URLs are generated.
