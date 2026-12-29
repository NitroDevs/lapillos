using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lapillos.Migrations;

/// <inheritdoc />
public partial class _20261229015108_Version41 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "Paraphrased",
            table: "Passages",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "JourneyPlans",
            columns: table => new
            {
                JourneyId = table.Column<Guid>(type: "TEXT", nullable: false),
                State = table.Column<string>(type: "TEXT", nullable: false),
                FinishedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_JourneyPlans", x => x.JourneyId);
                table.ForeignKey(
                    name: "FK_JourneyPlans_Journeys_JourneyId",
                    column: x => x.JourneyId,
                    principalTable: "Journeys",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "JourneyPlans");

        migrationBuilder.DropColumn(
            name: "Paraphrased",
            table: "Passages");
    }
}
