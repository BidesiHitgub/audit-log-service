using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AuditLog.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261210221844_AddSensitiveValues : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "sensitive_values",
            columns: table => new
            {
                sequence = table.Column<long>(type: "bigint", nullable: false),
                field_path = table.Column<string>(type: "text", nullable: false),
                value = table.Column<string>(type: "text", nullable: true),
                redacted_at = table.Column<DateTime>(type: "timestamptz", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_sensitive_values", x => new { x.sequence, x.field_path });
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "sensitive_values");
    }
}
