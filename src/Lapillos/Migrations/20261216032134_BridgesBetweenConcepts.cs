using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lapillos.Migrations;

/// <inheritdoc />
public partial class _20261216032134_BridgesBetweenConcepts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "ToId",
            table: "Bridges",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Why",
            table: "Bridges",
            type: "TEXT",
            maxLength: 80,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_Bridges_ToId",
            table: "Bridges",
            column: "ToId");

        migrationBuilder.AddForeignKey(
            name: "FK_Bridges_Concepts_ToId",
            table: "Bridges",
            column: "ToId",
            principalTable: "Concepts",
            principalColumn: "Id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_Bridges_Concepts_ToId",
            table: "Bridges");

        migrationBuilder.DropIndex(
            name: "IX_Bridges_ToId",
            table: "Bridges");

        migrationBuilder.DropColumn(
            name: "ToId",
            table: "Bridges");

        migrationBuilder.DropColumn(
            name: "Why",
            table: "Bridges");
    }
}
