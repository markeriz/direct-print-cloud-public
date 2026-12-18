using DirectPrintCloud.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace DirectPrintCloud.Infrastructure.Persistence.Migrations;

[DbContext(typeof(DirectPrintCloudDbContext))]
[Migration("20261218100000_AddRefreshTokenFamily")]
public sealed class AddRefreshTokenFamily : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
ALTER TABLE refresh_tokens ADD COLUMN IF NOT EXISTS "FamilyId" uuid;
UPDATE refresh_tokens SET "FamilyId" = gen_random_uuid() WHERE "FamilyId" IS NULL;
ALTER TABLE refresh_tokens ALTER COLUMN "FamilyId" SET NOT NULL;
CREATE INDEX IF NOT EXISTS "IX_refresh_tokens_FamilyId"
    ON refresh_tokens ("FamilyId");
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
DROP INDEX IF EXISTS "IX_refresh_tokens_FamilyId";
ALTER TABLE refresh_tokens DROP COLUMN IF EXISTS "FamilyId";
""");
    }
}
