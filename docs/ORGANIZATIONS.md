# Organizations

Organizations are isolated by membership and organization ID.

The JWT carries an organization context. Clients may supply `X-Organization-Id`, but server membership checks are always required.

Roles:

- Owner
- Admin
- User

The final Owner cannot be removed or demoted.
