using DirectPrintCloud.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace DirectPrintCloud.Infrastructure.Persistence.Migrations;

[DbContext(typeof(DirectPrintCloudDbContext))]
[Migration("20261219000000_Stage71ContractHardening")]
public sealed class Stage71ContractHardening : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
ALTER TABLE print_job_events
ADD COLUMN IF NOT EXISTS "CorrelationPayloadHash" varchar(64) NULL;
ALTER TABLE print_job_events
ADD COLUMN IF NOT EXISTS "CorrelationIdentityVersion" varchar(32) NULL;

DO $$
BEGIN
  IF EXISTS (
    SELECT 1
    FROM print_job_events
    GROUP BY "PrintJobId", "CorrelationId"
    HAVING COUNT(*) > 1
  ) THEN
    RAISE EXCEPTION 'Stage 7.1 migration cannot add event correlation uniqueness: duplicate PrintJobId/CorrelationId evidence exists.';
  END IF;
END $$;

CREATE UNIQUE INDEX IF NOT EXISTS "IX_print_job_events_job_correlation"
ON print_job_events ("PrintJobId", "CorrelationId");

CREATE TABLE printer_discovery (
  "Id" uuid PRIMARY KEY,
  "OrganizationId" uuid NOT NULL REFERENCES organizations("Id") ON DELETE CASCADE,
  "AgentId" uuid NOT NULL REFERENCES agents("Id") ON DELETE CASCADE,
  "SystemIdentifier" varchar(500) NOT NULL,
  "DisplayName" varchar(200) NOT NULL,
  "DriverName" varchar(500) NULL,
  "ConnectionType" varchar(100) NULL,
  "CapabilitiesJson" text NULL,
  "Available" boolean NOT NULL DEFAULT true,
  "DiscoveredAtUtc" timestamptz NOT NULL,
  "LastSyncedAtUtc" timestamptz NOT NULL,
  UNIQUE ("OrganizationId", "AgentId", "SystemIdentifier")
);
CREATE INDEX ix_printer_discovery_org_agent_available
ON printer_discovery ("OrganizationId", "AgentId", "Available");
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
DROP TABLE IF EXISTS printer_discovery;
DROP INDEX IF EXISTS "IX_print_job_events_job_correlation";
ALTER TABLE print_job_events DROP COLUMN IF EXISTS "CorrelationPayloadHash";
ALTER TABLE print_job_events DROP COLUMN IF EXISTS "CorrelationIdentityVersion";
""");
    }
}
