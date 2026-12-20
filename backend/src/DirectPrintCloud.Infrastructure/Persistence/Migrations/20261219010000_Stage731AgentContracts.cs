using DirectPrintCloud.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace DirectPrintCloud.Infrastructure.Persistence.Migrations;

[DbContext(typeof(DirectPrintCloudDbContext))]
[Migration("20261219010000_Stage731AgentContracts")]
public sealed class Stage731AgentContracts : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "ActiveAttemptId",
            table: "print_jobs",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "AttemptId",
            table: "print_job_events",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "AgentVersion",
            table: "agents",
            type: "character varying(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "IsDefault",
            table: "printer_discovery",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<string>(
            name: "PaperSizesJson",
            table: "printer_discovery",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "SupportsColor",
            table: "printer_discovery",
            type: "boolean",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "SupportsDuplex",
            table: "printer_discovery",
            type: "boolean",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_print_jobs_ActiveAttemptId",
            table: "print_jobs",
            column: "ActiveAttemptId",
            unique: true,
            filter: "\"ActiveAttemptId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_print_job_events_PrintJobId_AttemptId",
            table: "print_job_events",
            columns: new[] { "PrintJobId", "AttemptId" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_print_jobs_ActiveAttemptId",
            table: "print_jobs");

        migrationBuilder.DropIndex(
            name: "IX_print_job_events_PrintJobId_AttemptId",
            table: "print_job_events");

        migrationBuilder.DropColumn(name: "ActiveAttemptId", table: "print_jobs");
        migrationBuilder.DropColumn(name: "AttemptId", table: "print_job_events");
        migrationBuilder.DropColumn(name: "AgentVersion", table: "agents");
        migrationBuilder.DropColumn(name: "IsDefault", table: "printer_discovery");
        migrationBuilder.DropColumn(name: "PaperSizesJson", table: "printer_discovery");
        migrationBuilder.DropColumn(name: "SupportsColor", table: "printer_discovery");
        migrationBuilder.DropColumn(name: "SupportsDuplex", table: "printer_discovery");
    }
}
