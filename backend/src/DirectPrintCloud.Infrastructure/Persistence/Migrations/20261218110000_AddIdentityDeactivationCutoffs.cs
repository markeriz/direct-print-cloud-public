using DirectPrintCloud.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace DirectPrintCloud.Infrastructure.Persistence.Migrations;

[DbContext(typeof(DirectPrintCloudDbContext))]
[Migration("20261218110000_AddIdentityDeactivationCutoffs")]
public sealed class AddIdentityDeactivationCutoffs : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
DELETE FROM refresh_tokens;
ALTER TABLE users ADD COLUMN IF NOT EXISTS "LastDeactivatedAtUtc" timestamptz NULL;
ALTER TABLE organization_memberships ADD COLUMN IF NOT EXISTS "LastDeactivatedAtUtc" timestamptz NULL;
ALTER TABLE organizations ADD COLUMN IF NOT EXISTS "LastDeactivatedAtUtc" timestamptz NULL;
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
ALTER TABLE users DROP COLUMN IF EXISTS "LastDeactivatedAtUtc";
ALTER TABLE organization_memberships DROP COLUMN IF EXISTS "LastDeactivatedAtUtc";
ALTER TABLE organizations DROP COLUMN IF EXISTS "LastDeactivatedAtUtc";
""");
    }
}
