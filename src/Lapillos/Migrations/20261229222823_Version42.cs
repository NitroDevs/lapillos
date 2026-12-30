using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lapillos.Migrations;

/// <inheritdoc />
public partial class _20261229222823_Version42 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "DatedEvents",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                Name = table.Column<string>(type: "TEXT", maxLength: 60, nullable: false),
                Date = table.Column<string>(type: "TEXT", maxLength: 25, nullable: false),
                Quote = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                Visibility = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                AgentName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                AgentReaderId = table.Column<Guid>(type: "TEXT", nullable: true),
                AgentReader = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                Model = table.Column<string>(type: "TEXT", nullable: true),
                WrittenAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                ConceptId = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DatedEvents", x => x.Id);
                table.ForeignKey(
                    name: "FK_DatedEvents_Concepts_ConceptId",
                    column: x => x.ConceptId,
                    principalTable: "Concepts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Eras",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                Name = table.Column<string>(type: "TEXT", maxLength: 60, nullable: false),
                Date = table.Column<string>(type: "TEXT", maxLength: 25, nullable: false),
                ConceptId = table.Column<int>(type: "INTEGER", nullable: true),
                AgentName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                AgentReaderId = table.Column<Guid>(type: "TEXT", nullable: true),
                AgentReader = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                Model = table.Column<string>(type: "TEXT", nullable: true),
                WrittenAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                JourneyId = table.Column<Guid>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Eras", x => x.Id);
                table.ForeignKey(
                    name: "FK_Eras_Concepts_ConceptId",
                    column: x => x.ConceptId,
                    principalTable: "Concepts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "FK_Eras_Journeys_JourneyId",
                    column: x => x.JourneyId,
                    principalTable: "Journeys",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_DatedEvents_ConceptId",
            table: "DatedEvents",
            column: "ConceptId");

        migrationBuilder.CreateIndex(
            name: "IX_Eras_ConceptId",
            table: "Eras",
            column: "ConceptId");

        migrationBuilder.CreateIndex(
            name: "IX_Eras_JourneyId",
            table: "Eras",
            column: "JourneyId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "DatedEvents");

        migrationBuilder.DropTable(
            name: "Eras");
    }
}
