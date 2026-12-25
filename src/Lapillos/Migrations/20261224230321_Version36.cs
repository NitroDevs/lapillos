using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lapillos.Migrations;

/// <inheritdoc />
public partial class _20261224230321_Version36 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "LinkedPages",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                Url = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                Title = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                PersonId = table.Column<Guid>(type: "TEXT", nullable: true),
                Reader = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                AddedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                ConceptId = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LinkedPages", x => x.Id);
                table.ForeignKey(
                    name: "FK_LinkedPages_Concepts_ConceptId",
                    column: x => x.ConceptId,
                    principalTable: "Concepts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_LinkedPages_People_PersonId",
                    column: x => x.PersonId,
                    principalTable: "People",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_LinkedPages_ConceptId_Url",
            table: "LinkedPages",
            columns: new[] { "ConceptId", "Url" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_LinkedPages_PersonId",
            table: "LinkedPages",
            column: "PersonId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "LinkedPages");
    }
}
