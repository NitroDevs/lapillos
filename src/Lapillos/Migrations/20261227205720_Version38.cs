using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lapillos.Migrations;

/// <inheritdoc />
public partial class _20261227205720_Version38 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "MapGooglePlaceId",
            table: "JourneyAssets",
            type: "TEXT",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<double>(
            name: "MapLatitude",
            table: "JourneyAssets",
            type: "REAL",
            nullable: true);

        migrationBuilder.AddColumn<double>(
            name: "MapLongitude",
            table: "JourneyAssets",
            type: "REAL",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "MapPlace",
            table: "JourneyAssets",
            type: "TEXT",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "MapZoom",
            table: "JourneyAssets",
            type: "INTEGER",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "MapGooglePlaceId",
            table: "JourneyAssets");

        migrationBuilder.DropColumn(
            name: "MapLatitude",
            table: "JourneyAssets");

        migrationBuilder.DropColumn(
            name: "MapLongitude",
            table: "JourneyAssets");

        migrationBuilder.DropColumn(
            name: "MapPlace",
            table: "JourneyAssets");

        migrationBuilder.DropColumn(
            name: "MapZoom",
            table: "JourneyAssets");
    }
}
