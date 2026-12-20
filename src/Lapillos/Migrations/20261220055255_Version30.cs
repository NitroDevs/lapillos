using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lapillos.Migrations;

/// <inheritdoc />
public partial class _20261220055255_Version30 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "JourneyAssets",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                JourneyId = table.Column<Guid>(type: "TEXT", nullable: false),
                Kind = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                Origin = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                Title = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                MediaType = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                Width = table.Column<int>(type: "INTEGER", nullable: false),
                Height = table.Column<int>(type: "INTEGER", nullable: false),
                Size = table.Column<long>(type: "INTEGER", nullable: false),
                Sha256 = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                Visibility = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                PersonId = table.Column<Guid>(type: "TEXT", nullable: false),
                Reader = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                AgentName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                AddedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_JourneyAssets", x => x.Id);
                table.ForeignKey(
                    name: "FK_JourneyAssets_Journeys_JourneyId",
                    column: x => x.JourneyId,
                    principalTable: "Journeys",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_JourneyAssets_People_PersonId",
                    column: x => x.PersonId,
                    principalTable: "People",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Associations",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                AssetId = table.Column<Guid>(type: "TEXT", nullable: false),
                ConceptId = table.Column<int>(type: "INTEGER", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Associations", x => x.Id);
                table.ForeignKey(
                    name: "FK_Associations_Concepts_ConceptId",
                    column: x => x.ConceptId,
                    principalTable: "Concepts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_Associations_JourneyAssets_AssetId",
                    column: x => x.AssetId,
                    principalTable: "JourneyAssets",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Associations_AssetId_ConceptId",
            table: "Associations",
            columns: new[] { "AssetId", "ConceptId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Associations_ConceptId",
            table: "Associations",
            column: "ConceptId");

        migrationBuilder.CreateIndex(
            name: "IX_JourneyAssets_JourneyId",
            table: "JourneyAssets",
            column: "JourneyId");

        migrationBuilder.CreateIndex(
            name: "IX_JourneyAssets_PersonId",
            table: "JourneyAssets",
            column: "PersonId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Associations");

        migrationBuilder.DropTable(
            name: "JourneyAssets");
    }
}
