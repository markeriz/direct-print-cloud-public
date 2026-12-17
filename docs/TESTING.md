# Testing

Unit tests:

```bash
dotnet test backend/tests/DirectPrintCloud.UnitTests/DirectPrintCloud.UnitTests.csproj --configuration Release
```

PostgreSQL integration tests:

```bash
dotnet test backend/tests/DirectPrintCloud.IntegrationTests/DirectPrintCloud.IntegrationTests.csproj --configuration Release
```

Set `ConnectionStrings__TestDatabase` to a disposable PostgreSQL database.

Integration tests must not run against production or personal data.
