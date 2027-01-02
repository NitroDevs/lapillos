using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lapillos.Migrations;

/// <inheritdoc />
public partial class _20270102070226_Version50 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "BridgeId",
            table: "Asks",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "LooseTopicId",
            table: "Asks",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Reach",
            table: "Asks",
            type: "TEXT",
            maxLength: 10,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "ReplacingId",
            table: "Asks",
            type: "TEXT",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "BridgeId",
            table: "Asks");

        migrationBuilder.DropColumn(
            name: "LooseTopicId",
            table: "Asks");

        migrationBuilder.DropColumn(
            name: "Reach",
            table: "Asks");

        migrationBuilder.DropColumn(
            name: "ReplacingId",
            table: "Asks");
    }
}
