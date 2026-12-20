using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lapillos.Migrations;

/// <inheritdoc />
public partial class _20261220155016_Version31 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "FromAgent",
            table: "JourneyAssets",
            type: "TEXT",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "FromAt",
            table: "JourneyAssets",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "FromConceptId",
            table: "JourneyAssets",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "FromConceptName",
            table: "JourneyAssets",
            type: "TEXT",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "FromModel",
            table: "JourneyAssets",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "FromPersonal",
            table: "JourneyAssets",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "FromProvider",
            table: "JourneyAssets",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "FromSectionId",
            table: "JourneyAssets",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "FromVersion",
            table: "JourneyAssets",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "FromWrittenAt",
            table: "JourneyAssets",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Text",
            table: "JourneyAssets",
            type: "TEXT",
            maxLength: 4000,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_JourneyAssets_FromConceptId",
            table: "JourneyAssets",
            column: "FromConceptId");

        migrationBuilder.CreateIndex(
            name: "IX_JourneyAssets_FromSectionId",
            table: "JourneyAssets",
            column: "FromSectionId");

        migrationBuilder.AddForeignKey(
            name: "FK_JourneyAssets_Concepts_FromConceptId",
            table: "JourneyAssets",
            column: "FromConceptId",
            principalTable: "Concepts",
            principalColumn: "Id",
            onDelete: ReferentialAction.SetNull);

        migrationBuilder.AddForeignKey(
            name: "FK_JourneyAssets_Sections_FromSectionId",
            table: "JourneyAssets",
            column: "FromSectionId",
            principalTable: "Sections",
            principalColumn: "Id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_JourneyAssets_Concepts_FromConceptId",
            table: "JourneyAssets");

        migrationBuilder.DropForeignKey(
            name: "FK_JourneyAssets_Sections_FromSectionId",
            table: "JourneyAssets");

        migrationBuilder.DropIndex(
            name: "IX_JourneyAssets_FromConceptId",
            table: "JourneyAssets");

        migrationBuilder.DropIndex(
            name: "IX_JourneyAssets_FromSectionId",
            table: "JourneyAssets");

        migrationBuilder.DropColumn(
            name: "FromAgent",
            table: "JourneyAssets");

        migrationBuilder.DropColumn(
            name: "FromAt",
            table: "JourneyAssets");

        migrationBuilder.DropColumn(
            name: "FromConceptId",
            table: "JourneyAssets");

        migrationBuilder.DropColumn(
            name: "FromConceptName",
            table: "JourneyAssets");

        migrationBuilder.DropColumn(
            name: "FromModel",
            table: "JourneyAssets");

        migrationBuilder.DropColumn(
            name: "FromPersonal",
            table: "JourneyAssets");

        migrationBuilder.DropColumn(
            name: "FromProvider",
            table: "JourneyAssets");

        migrationBuilder.DropColumn(
            name: "FromSectionId",
            table: "JourneyAssets");

        migrationBuilder.DropColumn(
            name: "FromVersion",
            table: "JourneyAssets");

        migrationBuilder.DropColumn(
            name: "FromWrittenAt",
            table: "JourneyAssets");

        migrationBuilder.DropColumn(
            name: "Text",
            table: "JourneyAssets");
    }
}
