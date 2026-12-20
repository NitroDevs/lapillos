using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lapillos.Migrations;

/// <inheritdoc />
public partial class _20261220204129_Version32 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "AutomaticDiagramExtraction",
            table: "People",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.UpdateData(
            table: "People",
            keyColumn: "Id",
            keyValue: new Guid("019b1a00-0000-7000-8000-000000000001"),
            column: "AutomaticDiagramExtraction",
            value: false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "AutomaticDiagramExtraction",
            table: "People");
    }
}
