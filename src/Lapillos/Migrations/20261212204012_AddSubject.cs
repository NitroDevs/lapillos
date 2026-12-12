using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lapillos.Migrations;

/// <inheritdoc />
public partial class _20261212204012_AddSubject : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Subject",
            table: "Journeys",
            type: "TEXT",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Subject",
            table: "Journeys");
    }
}
