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
  id uuid PRIMARY KEY,
  name varchar(200) NOT NULL,
  slug varchar(200) NOT NULL UNIQUE,
  is_active boolean NOT NULL DEFAULT true,
  created_at_utc timestamptz NOT NULL,
  updated_at_utc timestamptz NOT NULL
);

CREATE TABLE users (
  id uuid PRIMARY KEY,
  email varchar(320) NOT NULL,
  normalized_email varchar(320) NOT NULL UNIQUE,
  password_hash varchar(512) NOT NULL,
  display_name varchar(200) NOT NULL,
  is_active boolean NOT NULL DEFAULT true,
  created_at_utc timestamptz NOT NULL,
  updated_at_utc timestamptz NOT NULL,
  last_login_at_utc timestamptz NULL
);

CREATE TABLE organization_memberships (
  id uuid PRIMARY KEY,
  organization_id uuid NOT NULL REFERENCES organizations(id) ON DELETE CASCADE,
  user_id uuid NOT NULL REFERENCES users(id) ON DELETE CASCADE,
  role integer NOT NULL,
  is_active boolean NOT NULL DEFAULT true,
  created_at_utc timestamptz NOT NULL,
  UNIQUE (organization_id, user_id)
);

CREATE TABLE refresh_tokens (
  id uuid PRIMARY KEY,
  user_id uuid NOT NULL REFERENCES users(id) ON DELETE CASCADE,
  token_hash varchar(128) NOT NULL UNIQUE,
  created_at_utc timestamptz NOT NULL,
  expires_at_utc timestamptz NOT NULL,
  revoked_at_utc timestamptz NULL,
  replaced_by_token_id uuid NULL,
  created_by_ip_hash varchar(128) NULL
);
CREATE INDEX ix_refresh_tokens_user_expiry ON refresh_tokens(user_id, expires_at_utc);

CREATE TABLE agents (
  id uuid PRIMARY KEY,
  organization_id uuid NOT NULL REFERENCES organizations(id) ON DELETE RESTRICT,
  name varchar(200) NOT NULL,
  machine_identifier varchar(500) NOT NULL,
  credential_hash varchar(128) NOT NULL,
  credential_version integer NOT NULL DEFAULT 1,
  is_active boolean NOT NULL DEFAULT true,
  approval_status integer NOT NULL,
  last_heartbeat_at_utc timestamptz NULL,
  created_at_utc timestamptz NOT NULL,
  updated_at_utc timestamptz NOT NULL,
  revoked_at_utc timestamptz NULL,
  UNIQUE (organization_id, machine_identifier)
);

CREATE TABLE printers (
  id uuid PRIMARY KEY,
  organization_id uuid NOT NULL REFERENCES organizations(id) ON DELETE RESTRICT,
  name varchar(200) NOT NULL,
  description varchar(1000) NULL,
  agent_id uuid NULL REFERENCES agents(id) ON DELETE SET NULL,
  external_printer_identifier varchar(500) NULL,
  is_active boolean NOT NULL DEFAULT true,
  approval_status integer NOT NULL,
  created_at_utc timestamptz NOT NULL,
  updated_at_utc timestamptz NOT NULL,
  last_seen_at_utc timestamptz NULL
);
CREATE UNIQUE INDEX ix_printers_org_external ON printers(organization_id, external_printer_identifier);

CREATE TABLE enrollment_codes (
  id uuid PRIMARY KEY,
  organization_id uuid NOT NULL REFERENCES organizations(id) ON DELETE CASCADE,
  code_hash varchar(128) NOT NULL UNIQUE,
  expires_at_utc timestamptz NOT NULL,
  used_at_utc timestamptz NULL,
  created_at_utc timestamptz NOT NULL
);

CREATE TABLE documents (
  id uuid PRIMARY KEY,
  organization_id uuid NOT NULL REFERENCES organizations(id) ON DELETE RESTRICT,
  uploaded_by_user_id uuid NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
  original_file_name varchar(255) NOT NULL,
  storage_key varchar(500) NOT NULL,
  content_type varchar(255) NOT NULL,
  file_size_bytes bigint NOT NULL,
  sha256 varchar(64) NOT NULL,
  page_count integer NULL,
  created_at_utc timestamptz NOT NULL,
  expires_at_utc timestamptz NULL,
  scan_status integer NOT NULL
);
CREATE INDEX ix_documents_org_sha ON documents(organization_id, sha256);

CREATE TABLE print_jobs (
  id uuid PRIMARY KEY,
  organization_id uuid NOT NULL REFERENCES organizations(id) ON DELETE RESTRICT,
  document_id uuid NOT NULL REFERENCES documents(id) ON DELETE RESTRICT,
  printer_id uuid NOT NULL REFERENCES printers(id) ON DELETE RESTRICT,
  requested_by_user_id uuid NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
  idempotency_key varchar(200) NOT NULL,
  status integer NOT NULL,
  copies integer NOT NULL,
  paper_size varchar(50) NOT NULL,
  orientation varchar(20) NOT NULL,
  color_mode varchar(20) NOT NULL,
  duplex_mode varchar(20) NOT NULL,
  priority integer NOT NULL,
  created_at_utc timestamptz NOT NULL,
  updated_at_utc timestamptz NOT NULL,
  expires_at_utc timestamptz NOT NULL,
  lease_id uuid NULL,
  lease_expires_at_utc timestamptz NULL,
  assigned_agent_id uuid NULL REFERENCES agents(id) ON DELETE SET NULL,
  attempt_count integer NOT NULL,
  last_error_code varchar(100) NULL,
  last_error_message varchar(2000) NULL,
  UNIQUE (organization_id, requested_by_user_id, idempotency_key)
);
CREATE INDEX ix_print_jobs_queue ON print_jobs(status, priority, created_at_utc);
CREATE INDEX ix_print_jobs_lease ON print_jobs(assigned_agent_id, lease_expires_at_utc);

CREATE TABLE print_job_events (
  id uuid PRIMARY KEY,
  print_job_id uuid NOT NULL REFERENCES print_jobs(id) ON DELETE CASCADE,
  previous_status integer NULL,
  new_status integer NOT NULL,
  event_type varchar(100) NOT NULL,
  actor_type varchar(50) NOT NULL,
  actor_id uuid NULL,
  correlation_id varchar(100) NOT NULL,
  metadata_json text NULL,
  created_at_utc timestamptz NOT NULL
);
CREATE INDEX ix_print_job_events_job_time ON print_job_events(print_job_id, created_at_utc);

CREATE TABLE audit_events (
  id uuid PRIMARY KEY,
  organization_id uuid NULL,
  actor_user_id uuid NULL,
  actor_agent_id uuid NULL,
  action varchar(100) NOT NULL,
  resource_type varchar(100) NOT NULL,
  resource_id uuid NULL,
  correlation_id varchar(100) NOT NULL,
  metadata_json text NULL,
  created_at_utc timestamptz NOT NULL
);
CREATE INDEX ix_audit_events_org_time ON audit_events(organization_id, created_at_utc);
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
