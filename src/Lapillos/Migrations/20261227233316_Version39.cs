using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lapillos.Migrations;

/// <inheritdoc />
public partial class _20261227233316_Version39 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "ListedAt",
            table: "Journeys",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ListedToken",
            table: "Journeys",
            type: "TEXT",
            maxLength: 43,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_Journeys_ListedToken",
            table: "Journeys",
            column: "ListedToken",
            unique: true,
            filter: "ListedToken IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Journeys_ListedToken",
            table: "Journeys");

        migrationBuilder.DropColumn(
            name: "ListedAt",
            table: "Journeys");

        migrationBuilder.DropColumn(
            name: "ListedToken",
            table: "Journeys");
    }
}
