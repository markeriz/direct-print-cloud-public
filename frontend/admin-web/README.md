# DirectPrintCloud Admin Web

This Angular application is the DirectPrintCloud administration UI.

## Scope

The UI includes login, dashboard, organization, printer, agent, print-job, document, user/member, and audit placeholders.

The Audit Logs page is deferred because the current Backend does not expose an audit-listing endpoint.

## Development

Install dependencies:

```bash
npm ci
```

Run the development server:

```bash
npm start
```

Run tests:

```bash
npm test -- --watch=false
```

Run a production build:

```bash
npm run build -- --configuration production
```

The API base URL is configured in `src/app/core/api.service.ts`. Authentication uses the Backend contract and must not rely on browser storage for refresh credentials.
