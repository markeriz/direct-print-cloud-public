using DirectPrintCloud.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace DirectPrintCloud.Infrastructure.Persistence.Migrations;

[DbContext(typeof(DirectPrintCloudDbContext))]
[Migration("20261217120000_AddRefreshTokenOrganization")]
public sealed class AddRefreshTokenOrganization : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
DELETE FROM refresh_tokens;
ALTER TABLE refresh_tokens ADD COLUMN IF NOT EXISTS "OrganizationId" uuid;
ALTER TABLE refresh_tokens ALTER COLUMN "OrganizationId" SET NOT NULL;
ALTER TABLE refresh_tokens ADD COLUMN IF NOT EXISTS "LastUsedAtUtc" timestamptz;
UPDATE refresh_tokens SET "LastUsedAtUtc" = COALESCE("LastUsedAtUtc", "CreatedAtUtc", NOW()) WHERE "LastUsedAtUtc" IS NULL;
ALTER TABLE refresh_tokens ALTER COLUMN "LastUsedAtUtc" SET NOT NULL;
ALTER TABLE refresh_tokens ADD COLUMN IF NOT EXISTS "AbsoluteExpiresAtUtc" timestamptz;
UPDATE refresh_tokens SET "AbsoluteExpiresAtUtc" = "ExpiresAtUtc" WHERE "AbsoluteExpiresAtUtc" IS NULL;
ALTER TABLE refresh_tokens ALTER COLUMN "AbsoluteExpiresAtUtc" SET NOT NULL;
DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1
        FROM pg_constraint c
        WHERE c.conrelid = 'refresh_tokens'::regclass
          AND pg_get_constraintdef(c.oid) LIKE '%organizations("Id")%') THEN
        ALTER TABLE refresh_tokens
            ADD CONSTRAINT "FK_refresh_tokens_organizations_OrganizationId"
            FOREIGN KEY ("OrganizationId") REFERENCES organizations("Id") ON DELETE CASCADE;
    END IF;
END $$;
CREATE INDEX IF NOT EXISTS "IX_refresh_tokens_OrganizationId_UserId"
    ON refresh_tokens ("OrganizationId", "UserId");
CREATE INDEX IF NOT EXISTS "IX_refresh_tokens_ExpiresAtUtc_LastUsedAtUtc"
    ON refresh_tokens ("ExpiresAtUtc", "LastUsedAtUtc");
CREATE INDEX IF NOT EXISTS "IX_refresh_tokens_AbsoluteExpiresAtUtc"
    ON refresh_tokens ("AbsoluteExpiresAtUtc");
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
DROP INDEX IF EXISTS "IX_refresh_tokens_OrganizationId_UserId";
ALTER TABLE refresh_tokens DROP CONSTRAINT IF EXISTS "FK_refresh_tokens_organizations_OrganizationId";
ALTER TABLE refresh_tokens DROP COLUMN IF EXISTS "OrganizationId";
""");
    }
}
