using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lapillos.Migrations;

/// <inheritdoc />
public partial class _20270102010818_Version48 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Visibility",
            table: "Sections");

        migrationBuilder.DropColumn(
            name: "Visibility",
            table: "Passages");

        migrationBuilder.DropColumn(
            name: "FromPersonal",
            table: "JourneyAssets");

        migrationBuilder.DropColumn(
            name: "Visibility",
            table: "JourneyAssets");

        migrationBuilder.DropColumn(
            name: "Visibility",
            table: "DatedEvents");

        migrationBuilder.RenameColumn(
            name: "IncludesPersonal",
            table: "AgentTokens",
            newName: "OwnSources");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RenameColumn(
            name: "OwnSources",
            table: "AgentTokens",
            newName: "IncludesPersonal");

        migrationBuilder.AddColumn<string>(
            name: "Visibility",
            table: "Sections",
            type: "TEXT",
            maxLength: 10,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "Visibility",
            table: "Passages",
            type: "TEXT",
            maxLength: 10,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<bool>(
            name: "FromPersonal",
            table: "JourneyAssets",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Visibility",
            table: "JourneyAssets",
            type: "TEXT",
            maxLength: 10,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "Visibility",
            table: "DatedEvents",
            type: "TEXT",
            maxLength: 10,
            nullable: false,
            defaultValue: "");
    }
}
