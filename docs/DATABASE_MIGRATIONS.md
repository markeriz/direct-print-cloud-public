# Database Migrations

Migration name:

`20261217000000_InitialDirectPrintCloudSchema`

Apply migrations:

```bash
dotnet ef database update \
  --project backend/src/DirectPrintCloud.Infrastructure/DirectPrintCloud.Infrastructure.csproj \
  --startup-project backend/src/DirectPrintCloud.Api/DirectPrintCloud.Api.csproj
```

Set `ConnectionStrings__DirectPrintCloud` for the target environment.

The database migration is not destructive and must not be applied against production without operator review.
