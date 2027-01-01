using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lapillos.Migrations;

/// <inheritdoc />
public partial class _20270101060031_Version47 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Documents",
            table: "Asks",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Words",
            table: "Asks",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "WrittenAt",
            table: "Asks",
            type: "TEXT",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Documents",
            table: "Asks");

        migrationBuilder.DropColumn(
            name: "Words",
            table: "Asks");

        migrationBuilder.DropColumn(
            name: "WrittenAt",
            table: "Asks");
    }
}
