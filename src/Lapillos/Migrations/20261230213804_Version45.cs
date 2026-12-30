using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lapillos.Migrations;

/// <inheritdoc />
public partial class _20261230213804_Version45 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "HopEvidence",
            table: "Concepts",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ClosingEvidence",
            table: "Bridges",
            type: "TEXT",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "RuntimeSettings",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                BridgeChecks = table.Column<string>(type: "TEXT", nullable: false),
                ChangedBy = table.Column<Guid>(type: "TEXT", nullable: false),
                ChangedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RuntimeSettings", x => x.Id);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "RuntimeSettings");

        migrationBuilder.DropColumn(
            name: "HopEvidence",
            table: "Concepts");

        migrationBuilder.DropColumn(
            name: "ClosingEvidence",
            table: "Bridges");
    }
}
