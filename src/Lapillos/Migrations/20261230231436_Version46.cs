using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lapillos.Migrations;

/// <inheritdoc />
public partial class _20261230231436_Version46 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Asks",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Seq = table.Column<long>(type: "INTEGER", nullable: false),
                PersonId = table.Column<Guid>(type: "TEXT", nullable: false),
                Kind = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                JourneyId = table.Column<Guid>(type: "TEXT", nullable: false),
                ConceptIds = table.Column<string>(type: "TEXT", nullable: false),
                State = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                AskedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                WaitingSince = table.Column<DateTime>(type: "TEXT", nullable: false),
                TokenId = table.Column<Guid>(type: "TEXT", nullable: true),
                By = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                Note = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                Done = table.Column<int>(type: "INTEGER", nullable: true),
                Of = table.Column<int>(type: "INTEGER", nullable: true),
                HeardAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                EndedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Asks", x => x.Id);
                table.ForeignKey(
                    name: "FK_Asks_AgentTokens_TokenId",
                    column: x => x.TokenId,
                    principalTable: "AgentTokens",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "FK_Asks_Journeys_JourneyId",
                    column: x => x.JourneyId,
                    principalTable: "Journeys",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_Asks_People_PersonId",
                    column: x => x.PersonId,
                    principalTable: "People",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Asks_JourneyId",
            table: "Asks",
            column: "JourneyId");

        migrationBuilder.CreateIndex(
            name: "IX_Asks_PersonId",
            table: "Asks",
            column: "PersonId");

        migrationBuilder.CreateIndex(
            name: "IX_Asks_TokenId",
            table: "Asks",
            column: "TokenId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Asks");
    }
}
