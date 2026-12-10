using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AuditLog.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261210201757_AddChainHead : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "chain_head",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false),
                hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_chain_head", x => x.id);
                table.CheckConstraint("CK_chain_head_single_row", "id = 1");
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "chain_head");
    }
}
