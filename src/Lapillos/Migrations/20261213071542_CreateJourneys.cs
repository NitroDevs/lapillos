using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lapillos.Migrations;

/// <inheritdoc />
public partial class _20261213071542_CreateJourneys : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Journeys",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                OwnerId = table.Column<string>(type: "TEXT", nullable: false),
                StartedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                Sources = table.Column<string>(type: "TEXT", nullable: false),
                Subject = table.Column<string>(type: "TEXT", nullable: true),
                LastReadConceptId = table.Column<int>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Journeys", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Concepts",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                Name = table.Column<string>(type: "TEXT", nullable: false),
                NameKey = table.Column<string>(type: "TEXT", nullable: false),
                Why = table.Column<string>(type: "TEXT", nullable: false),
                ParentId = table.Column<int>(type: "INTEGER", nullable: true),
                Origin = table.Column<string>(type: "TEXT", nullable: false),
                Side = table.Column<int>(type: "INTEGER", nullable: false),
                Tone = table.Column<int>(type: "INTEGER", nullable: false),
                Summary = table.Column<string>(type: "TEXT", nullable: false),
                Reader = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                AnchorSourceId = table.Column<string>(type: "TEXT", maxLength: 40, nullable: true),
                AnchorKey = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                SuggestedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                ExploredAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                OpenedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                JourneyId = table.Column<Guid>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Concepts", x => x.Id);
                table.ForeignKey(
                    name: "FK_Concepts_Concepts_ParentId",
                    column: x => x.ParentId,
                    principalTable: "Concepts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_Concepts_Journeys_JourneyId",
                    column: x => x.JourneyId,
                    principalTable: "Journeys",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "CrossLinks",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                FromId = table.Column<int>(type: "INTEGER", nullable: false),
                ToId = table.Column<int>(type: "INTEGER", nullable: false),
                Label = table.Column<string>(type: "TEXT", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                JourneyId = table.Column<Guid>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CrossLinks", x => x.Id);
                table.ForeignKey(
                    name: "FK_CrossLinks_Concepts_FromId",
                    column: x => x.FromId,
                    principalTable: "Concepts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_CrossLinks_Concepts_ToId",
                    column: x => x.ToId,
                    principalTable: "Concepts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_CrossLinks_Journeys_JourneyId",
                    column: x => x.JourneyId,
                    principalTable: "Journeys",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "ModelCalls",
            columns: table => new
            {
                Id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                At = table.Column<DateTime>(type: "TEXT", nullable: false),
                Provider = table.Column<string>(type: "TEXT", nullable: false),
                Model = table.Column<string>(type: "TEXT", nullable: false),
                Kind = table.Column<string>(type: "TEXT", nullable: true),
                JourneyId = table.Column<Guid>(type: "TEXT", nullable: true),
                ConceptId = table.Column<int>(type: "INTEGER", nullable: true),
                InputTokens = table.Column<long>(type: "INTEGER", nullable: false),
                CachedInputTokens = table.Column<long>(type: "INTEGER", nullable: false),
                OutputTokens = table.Column<long>(type: "INTEGER", nullable: false),
                ReasoningTokens = table.Column<long>(type: "INTEGER", nullable: false),
                Cost = table.Column<decimal>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ModelCalls", x => x.Id);
                table.ForeignKey(
                    name: "FK_ModelCalls_Concepts_ConceptId",
                    column: x => x.ConceptId,
                    principalTable: "Concepts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "FK_ModelCalls_Journeys_JourneyId",
                    column: x => x.JourneyId,
                    principalTable: "Journeys",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "Sections",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                Position = table.Column<int>(type: "INTEGER", nullable: false),
                Text = table.Column<string>(type: "TEXT", nullable: false),
                Model = table.Column<string>(type: "TEXT", nullable: false),
                Provider = table.Column<string>(type: "TEXT", nullable: true),
                Version = table.Column<int>(type: "INTEGER", nullable: false),
                WrittenAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                Asset_SourceId = table.Column<string>(type: "TEXT", maxLength: 40, nullable: true),
                Asset_Title = table.Column<string>(type: "TEXT", nullable: true),
                Asset_Key = table.Column<string>(type: "TEXT", nullable: true),
                Asset_Url = table.Column<string>(type: "TEXT", nullable: true),
                Asset_Width = table.Column<int>(type: "INTEGER", nullable: true),
                Asset_Height = table.Column<int>(type: "INTEGER", nullable: true),
                Asset_Author = table.Column<string>(type: "TEXT", nullable: true),
                Asset_Licence = table.Column<string>(type: "TEXT", nullable: true),
                TopicId = table.Column<int>(type: "INTEGER", nullable: true),
                ConceptId = table.Column<int>(type: "INTEGER", nullable: true),
                EarlierConceptId = table.Column<int>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Sections", x => x.Id);
                table.CheckConstraint("CK_Sections_OneText", "(ConceptId IS NULL) <> (EarlierConceptId IS NULL)");
                table.ForeignKey(
                    name: "FK_Sections_Concepts_ConceptId",
                    column: x => x.ConceptId,
                    principalTable: "Concepts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_Sections_Concepts_EarlierConceptId",
                    column: x => x.EarlierConceptId,
                    principalTable: "Concepts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_Sections_Concepts_TopicId",
                    column: x => x.TopicId,
                    principalTable: "Concepts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "Visits",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                ConceptId = table.Column<int>(type: "INTEGER", nullable: false),
                At = table.Column<DateTime>(type: "TEXT", nullable: false),
                JourneyId = table.Column<Guid>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Visits", x => x.Id);
                table.ForeignKey(
                    name: "FK_Visits_Concepts_ConceptId",
                    column: x => x.ConceptId,
                    principalTable: "Concepts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_Visits_Journeys_JourneyId",
                    column: x => x.JourneyId,
                    principalTable: "Journeys",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Highlights",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                Words = table.Column<string>(type: "TEXT", nullable: false),
                Start = table.Column<int>(type: "INTEGER", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                TopicId = table.Column<int>(type: "INTEGER", nullable: false),
                SectionId = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Highlights", x => x.Id);
                table.ForeignKey(
                    name: "FK_Highlights_Concepts_TopicId",
                    column: x => x.TopicId,
                    principalTable: "Concepts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_Highlights_Sections_SectionId",
                    column: x => x.SectionId,
                    principalTable: "Sections",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Passages",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                Number = table.Column<int>(type: "INTEGER", nullable: false),
                SourceId = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                Title = table.Column<string>(type: "TEXT", nullable: false),
                Heading = table.Column<string>(type: "TEXT", nullable: true),
                Text = table.Column<string>(type: "TEXT", nullable: false),
                Locator = table.Column<string>(type: "TEXT", nullable: true),
                RetrievedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                ItemKey = table.Column<string>(type: "TEXT", nullable: true),
                Byline = table.Column<string>(type: "TEXT", nullable: true),
                Handle = table.Column<string>(type: "TEXT", nullable: true),
                Presentation = table.Column<string>(type: "TEXT", nullable: false),
                SectionId = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Passages", x => x.Id);
                table.ForeignKey(
                    name: "FK_Passages_Sections_SectionId",
                    column: x => x.SectionId,
                    principalTable: "Sections",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "SectionSources",
            columns: table => new
            {
                SourceId = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                SectionId = table.Column<int>(type: "INTEGER", nullable: false),
                Use = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SectionSources", x => new { x.SectionId, x.SourceId });
                table.ForeignKey(
                    name: "FK_SectionSources_Sections_SectionId",
                    column: x => x.SectionId,
                    principalTable: "Sections",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Concepts_ExploredOnce",
            table: "Concepts",
            columns: new[] { "JourneyId", "NameKey" },
            unique: true,
            filter: "ExploredAt IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Concepts_OneRoot",
            table: "Concepts",
            column: "JourneyId",
            unique: true,
            filter: "ParentId IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Concepts_ParentId",
            table: "Concepts",
            column: "ParentId");

        migrationBuilder.CreateIndex(
            name: "IX_CrossLinks_FromId_ToId",
            table: "CrossLinks",
            columns: new[] { "FromId", "ToId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_CrossLinks_JourneyId",
            table: "CrossLinks",
            column: "JourneyId");

        migrationBuilder.CreateIndex(
            name: "IX_CrossLinks_ToId",
            table: "CrossLinks",
            column: "ToId");

        migrationBuilder.CreateIndex(
            name: "IX_Highlights_SectionId",
            table: "Highlights",
            column: "SectionId");

        migrationBuilder.CreateIndex(
            name: "IX_Highlights_TopicId",
            table: "Highlights",
            column: "TopicId");

        migrationBuilder.CreateIndex(
            name: "IX_Journeys_OwnerId_UpdatedAt",
            table: "Journeys",
            columns: new[] { "OwnerId", "UpdatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_ModelCalls_At",
            table: "ModelCalls",
            column: "At");

        migrationBuilder.CreateIndex(
            name: "IX_ModelCalls_ConceptId",
            table: "ModelCalls",
            column: "ConceptId");

        migrationBuilder.CreateIndex(
            name: "IX_ModelCalls_JourneyId",
            table: "ModelCalls",
            column: "JourneyId");

        migrationBuilder.CreateIndex(
            name: "IX_Passages_SectionId_Number",
            table: "Passages",
            columns: new[] { "SectionId", "Number" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Sections_ConceptId_Position",
            table: "Sections",
            columns: new[] { "ConceptId", "Position" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Sections_EarlierConceptId_Version_Position",
            table: "Sections",
            columns: new[] { "EarlierConceptId", "Version", "Position" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Sections_TopicId",
            table: "Sections",
            column: "TopicId");

        migrationBuilder.CreateIndex(
            name: "IX_Visits_ConceptId",
            table: "Visits",
            column: "ConceptId");

        migrationBuilder.CreateIndex(
            name: "IX_Visits_JourneyId",
            table: "Visits",
            column: "JourneyId");

        // Keyword search over explored Concepts, kept up to date by LapillosDb.IndexAsync rather than by triggers,
        // which SQLite drops when a migration rebuilds a table. The rowid is the Concept's id. tokenchars keeps
        // "C++" and "C#" whole words.
        migrationBuilder.Sql("""
            CREATE VIRTUAL TABLE ConceptSearch USING fts5(
                Name, Summary, Body, tokenize = "porter unicode61 tokenchars '+#'");
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE ConceptSearch;");

        migrationBuilder.DropTable(
            name: "CrossLinks");

        migrationBuilder.DropTable(
            name: "Highlights");

        migrationBuilder.DropTable(
            name: "ModelCalls");

        migrationBuilder.DropTable(
            name: "Passages");

        migrationBuilder.DropTable(
            name: "SectionSources");

        migrationBuilder.DropTable(
            name: "Visits");

        migrationBuilder.DropTable(
            name: "Sections");

        migrationBuilder.DropTable(
            name: "Concepts");

        migrationBuilder.DropTable(
            name: "Journeys");
    }
}
