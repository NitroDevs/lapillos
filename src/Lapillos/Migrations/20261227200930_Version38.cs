using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lapillos.Migrations;

/// <inheritdoc />
public partial class _20261227200930_Version38 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "FromReplyId",
            table: "LooseTopics",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AlterColumn<int>(
            name: "ConceptId",
            table: "Chats",
            type: "INTEGER",
            nullable: true,
            oldClrType: typeof(int),
            oldType: "INTEGER");

        migrationBuilder.AddColumn<int>(
            name: "LeftOut",
            table: "ChatEntries",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<string>(
            name: "Suggested",
            table: "ChatEntries",
            type: "TEXT",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_LooseTopics_FromReplyId",
            table: "LooseTopics",
            column: "FromReplyId");

        migrationBuilder.CreateIndex(
            name: "IX_Chats_WholeJourney",
            table: "Chats",
            columns: new[] { "JourneyId", "PersonId" },
            unique: true,
            filter: "ConceptId IS NULL");

        migrationBuilder.AddForeignKey(
            name: "FK_LooseTopics_ChatEntries_FromReplyId",
            table: "LooseTopics",
            column: "FromReplyId",
            principalTable: "ChatEntries",
            principalColumn: "Id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_LooseTopics_ChatEntries_FromReplyId",
            table: "LooseTopics");

        migrationBuilder.DropIndex(
            name: "IX_LooseTopics_FromReplyId",
            table: "LooseTopics");

        migrationBuilder.DropIndex(
            name: "IX_Chats_WholeJourney",
            table: "Chats");

        migrationBuilder.DropColumn(
            name: "FromReplyId",
            table: "LooseTopics");

        migrationBuilder.DropColumn(
            name: "LeftOut",
            table: "ChatEntries");

        migrationBuilder.DropColumn(
            name: "Suggested",
            table: "ChatEntries");

        migrationBuilder.AlterColumn<int>(
            name: "ConceptId",
            table: "Chats",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0,
            oldClrType: typeof(int),
            oldType: "INTEGER",
            oldNullable: true);
    }
}
