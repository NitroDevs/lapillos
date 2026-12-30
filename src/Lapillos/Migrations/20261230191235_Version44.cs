using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lapillos.Migrations;

/// <inheritdoc />
public partial class _20261230191235_Version44 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "WikipediaLinked",
            table: "Concepts",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "ClosingWikipediaLinked",
            table: "Bridges",
            type: "INTEGER",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "WikipediaLinked",
            table: "Concepts");

        migrationBuilder.DropColumn(
            name: "ClosingWikipediaLinked",
            table: "Bridges");
    }
}
