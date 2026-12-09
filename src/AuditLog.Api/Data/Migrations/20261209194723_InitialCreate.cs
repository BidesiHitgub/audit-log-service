using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AuditLog.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261209194723_InitialCreate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "audit_events",
            columns: table => new
            {
                sequence = table.Column<long>(type: "bigint", nullable: false),
                idempotency_key = table.Column<string>(type: "text", nullable: false),
                event_type = table.Column<string>(type: "text", nullable: false),
                actor_id = table.Column<string>(type: "text", nullable: false),
                resource_type = table.Column<string>(type: "text", nullable: false),
                resource_id = table.Column<string>(type: "text", nullable: false),
                payload = table.Column<string>(type: "jsonb", nullable: false),
                created_at = table.Column<DateTime>(type: "timestamptz", nullable: false),
                content_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                previous_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                record_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_audit_events", x => x.sequence);
            });

        migrationBuilder.CreateIndex(
            name: "IX_audit_events_idempotency_key",
            table: "audit_events",
            column: "idempotency_key",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "audit_events");
    }
}
