using DirectPrintCloud.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace DirectPrintCloud.Infrastructure.Persistence.Migrations;

[DbContext(typeof(DirectPrintCloudDbContext))]
[Migration("20261217000000_InitialDirectPrintCloudSchema")]
public sealed class InitialDirectPrintCloudSchema : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
CREATE TABLE organizations (
  "Id" uuid PRIMARY KEY,
  "Name" varchar(200) NOT NULL,
  "Slug" varchar(200) NOT NULL UNIQUE,
  "IsActive" boolean NOT NULL DEFAULT true,
  "CreatedAtUtc" timestamptz NOT NULL,
  "UpdatedAtUtc" timestamptz NOT NULL
);

CREATE TABLE users (
  "Id" uuid PRIMARY KEY,
  "Email" varchar(320) NOT NULL,
  "NormalizedEmail" varchar(320) NOT NULL UNIQUE,
  "PasswordHash" varchar(512) NOT NULL,
  "DisplayName" varchar(200) NOT NULL,
  "IsActive" boolean NOT NULL DEFAULT true,
  "CreatedAtUtc" timestamptz NOT NULL,
  "UpdatedAtUtc" timestamptz NOT NULL,
  "LastLoginAtUtc" timestamptz NULL
);

CREATE TABLE organization_memberships (
  "Id" uuid PRIMARY KEY,
  "OrganizationId" uuid NOT NULL REFERENCES organizations("Id") ON DELETE CASCADE,
  "UserId" uuid NOT NULL REFERENCES users("Id") ON DELETE CASCADE,
  "Role" integer NOT NULL,
  "IsActive" boolean NOT NULL DEFAULT true,
  "CreatedAtUtc" timestamptz NOT NULL,
  UNIQUE ("OrganizationId", "UserId")
);

CREATE TABLE refresh_tokens (
  "Id" uuid PRIMARY KEY,
  "UserId" uuid NOT NULL REFERENCES users("Id") ON DELETE CASCADE,
  "OrganizationId" uuid NOT NULL REFERENCES organizations("Id") ON DELETE CASCADE,
  "TokenHash" varchar(128) NOT NULL UNIQUE,
  "CreatedAtUtc" timestamptz NOT NULL,
  "ExpiresAtUtc" timestamptz NOT NULL,
  "AbsoluteExpiresAtUtc" timestamptz NOT NULL DEFAULT NOW() + INTERVAL '30 days',
  "RevokedAtUtc" timestamptz NULL,
  "ReplacedByTokenId" uuid NULL,
  "LastUsedAtUtc" timestamptz NOT NULL DEFAULT NOW(),
  "CreatedByIpHash" varchar(128) NULL
);
CREATE INDEX ix_refresh_tokens_user_expiry ON refresh_tokens("UserId", "ExpiresAtUtc");
CREATE INDEX ix_refresh_tokens_expiry_last_used ON refresh_tokens("ExpiresAtUtc", "LastUsedAtUtc");
CREATE INDEX ix_refresh_tokens_absolute_expiry ON refresh_tokens("AbsoluteExpiresAtUtc");
CREATE INDEX ix_refresh_tokens_org_user ON refresh_tokens("OrganizationId", "UserId");

CREATE TABLE agents (
  "Id" uuid PRIMARY KEY,
  "OrganizationId" uuid NOT NULL REFERENCES organizations("Id") ON DELETE RESTRICT,
  "Name" varchar(200) NOT NULL,
  "MachineIdentifier" varchar(500) NOT NULL,
  "CredentialHash" varchar(128) NOT NULL,
  "CredentialVersion" integer NOT NULL DEFAULT 1,
  "IsActive" boolean NOT NULL DEFAULT true,
  "ApprovalStatus" integer NOT NULL,
  "LastHeartbeatAtUtc" timestamptz NULL,
  "CreatedAtUtc" timestamptz NOT NULL,
  "UpdatedAtUtc" timestamptz NOT NULL,
  "RevokedAtUtc" timestamptz NULL,
  UNIQUE ("OrganizationId", "MachineIdentifier")
);

CREATE TABLE printers (
  "Id" uuid PRIMARY KEY,
  "OrganizationId" uuid NOT NULL REFERENCES organizations("Id") ON DELETE RESTRICT,
  "Name" varchar(200) NOT NULL,
  "Description" varchar(1000) NULL,
  "AgentId" uuid NULL REFERENCES agents("Id") ON DELETE SET NULL,
  "ExternalPrinterIdentifier" varchar(500) NULL,
  "IsActive" boolean NOT NULL DEFAULT true,
  "ApprovalStatus" integer NOT NULL,
  "CreatedAtUtc" timestamptz NOT NULL,
  "UpdatedAtUtc" timestamptz NOT NULL,
  "LastSeenAtUtc" timestamptz NULL
);
CREATE UNIQUE INDEX ix_printers_org_external ON printers("OrganizationId", "ExternalPrinterIdentifier");

CREATE TABLE enrollment_codes (
  "Id" uuid PRIMARY KEY,
  "OrganizationId" uuid NOT NULL REFERENCES organizations("Id") ON DELETE CASCADE,
  "CodeHash" varchar(128) NOT NULL UNIQUE,
  "ExpiresAtUtc" timestamptz NOT NULL,
  "UsedAtUtc" timestamptz NULL,
  "CreatedAtUtc" timestamptz NOT NULL
);

CREATE TABLE documents (
  "Id" uuid PRIMARY KEY,
  "OrganizationId" uuid NOT NULL REFERENCES organizations("Id") ON DELETE RESTRICT,
  "UploadedByUserId" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
  "OriginalFileName" varchar(255) NOT NULL,
  "StorageKey" varchar(500) NOT NULL,
  "ContentType" varchar(255) NOT NULL,
  "FileSizeBytes" bigint NOT NULL,
  "Sha256" varchar(64) NOT NULL,
  "PageCount" integer NULL,
  "CreatedAtUtc" timestamptz NOT NULL,
  "ExpiresAtUtc" timestamptz NULL,
  "ScanStatus" integer NOT NULL
);
CREATE INDEX ix_documents_org_sha ON documents("OrganizationId", "Sha256");

CREATE TABLE print_jobs (
  "Id" uuid PRIMARY KEY,
  "OrganizationId" uuid NOT NULL REFERENCES organizations("Id") ON DELETE RESTRICT,
  "DocumentId" uuid NOT NULL REFERENCES documents("Id") ON DELETE RESTRICT,
  "PrinterId" uuid NOT NULL REFERENCES printers("Id") ON DELETE RESTRICT,
  "RequestedByUserId" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
  "IdempotencyKey" varchar(200) NOT NULL,
  "Status" integer NOT NULL,
  "Copies" integer NOT NULL,
  "PaperSize" varchar(50) NOT NULL,
  "Orientation" varchar(20) NOT NULL,
  "ColorMode" varchar(20) NOT NULL,
  "DuplexMode" varchar(20) NOT NULL,
  "Priority" integer NOT NULL,
  "CreatedAtUtc" timestamptz NOT NULL,
  "UpdatedAtUtc" timestamptz NOT NULL,
  "ExpiresAtUtc" timestamptz NOT NULL,
  "LeaseId" uuid NULL,
  "LeaseExpiresAtUtc" timestamptz NULL,
  "AssignedAgentId" uuid NULL REFERENCES agents("Id") ON DELETE SET NULL,
  "AttemptCount" integer NOT NULL,
  "LastErrorCode" varchar(100) NULL,
  "LastErrorMessage" varchar(2000) NULL,
  UNIQUE ("OrganizationId", "RequestedByUserId", "IdempotencyKey")
);
CREATE INDEX ix_print_jobs_queue ON print_jobs("Status", "Priority", "CreatedAtUtc");
CREATE INDEX ix_print_jobs_lease ON print_jobs("AssignedAgentId", "LeaseExpiresAtUtc");

CREATE TABLE print_job_events (
  "Id" uuid PRIMARY KEY,
  "PrintJobId" uuid NOT NULL REFERENCES print_jobs("Id") ON DELETE CASCADE,
  "PreviousStatus" integer NULL,
  "NewStatus" integer NOT NULL,
  "EventType" varchar(100) NOT NULL,
  "ActorType" varchar(50) NOT NULL,
  "ActorId" uuid NULL,
  "CorrelationId" varchar(100) NOT NULL,
  "MetadataJson" text NULL,
  "CreatedAtUtc" timestamptz NOT NULL
);

CREATE TABLE audit_events (
  "Id" uuid PRIMARY KEY,
  "OrganizationId" uuid NULL,
  "ActorUserId" uuid NULL,
  "ActorAgentId" uuid NULL,
  "Action" varchar(100) NOT NULL,
  "ResourceType" varchar(100) NOT NULL,
  "ResourceId" uuid NULL,
  "CorrelationId" varchar(100) NOT NULL,
  "MetadataJson" text NULL,
  "CreatedAtUtc" timestamptz NOT NULL
);
CREATE INDEX ix_audit_events_org_time ON audit_events("OrganizationId", "CreatedAtUtc");
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
DROP TABLE IF EXISTS audit_events;
DROP TABLE IF EXISTS print_job_events;
DROP TABLE IF EXISTS print_jobs;
DROP TABLE IF EXISTS documents;
DROP TABLE IF EXISTS enrollment_codes;
DROP TABLE IF EXISTS printers;
DROP TABLE IF EXISTS agents;
DROP TABLE IF EXISTS refresh_tokens;
DROP TABLE IF EXISTS organization_memberships;
DROP TABLE IF EXISTS users;
DROP TABLE IF EXISTS organizations;
""");
    }
}
