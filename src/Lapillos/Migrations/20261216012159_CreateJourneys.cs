using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lapillos.Migrations;

/// <inheritdoc />
public partial class _20261216012159_CreateJourneys : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "People",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                Email = table.Column<string>(type: "TEXT", maxLength: 254, nullable: true, collation: "NOCASE"),
                EmailConfirmed = table.Column<bool>(type: "INTEGER", nullable: false),
                Role = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                InvitedById = table.Column<Guid>(type: "TEXT", nullable: true),
                RemovedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                DefaultSources = table.Column<string>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_People", x => x.Id);
                table.ForeignKey(
                    name: "FK_People_People_InvitedById",
                    column: x => x.InvitedById,
                    principalTable: "People",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "AgentTokens",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                PersonId = table.Column<Guid>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                TokenHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                Access = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                IncludesPersonal = table.Column<bool>(type: "INTEGER", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                ExpiresAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                LastUsedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AgentTokens", x => x.Id);
                table.ForeignKey(
                    name: "FK_AgentTokens_People_PersonId",
                    column: x => x.PersonId,
                    principalTable: "People",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Invites",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                TokenHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                Role = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                Email = table.Column<string>(type: "TEXT", maxLength: 254, nullable: true, collation: "NOCASE"),
                Note = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                CreatedById = table.Column<Guid>(type: "TEXT", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                ExpiresAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                UsedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                UsedById = table.Column<Guid>(type: "TEXT", nullable: true),
                RevokedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Invites", x => x.Id);
                table.ForeignKey(
                    name: "FK_Invites_People_CreatedById",
                    column: x => x.CreatedById,
                    principalTable: "People",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Invites_People_UsedById",
                    column: x => x.UsedById,
                    principalTable: "People",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Journeys",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                OwnerId = table.Column<Guid>(type: "TEXT", nullable: false),
                StartedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                Sources = table.Column<string>(type: "TEXT", nullable: false),
                Goal = table.Column<string>(type: "TEXT", nullable: true),
                Subject = table.Column<string>(type: "TEXT", nullable: true),
                Sharing = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                SharedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                PublicToken = table.Column<string>(type: "TEXT", maxLength: 43, nullable: true),
                PublicSince = table.Column<DateTime>(type: "TEXT", nullable: true),
                ArchivedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                LockedById = table.Column<Guid>(type: "TEXT", nullable: true),
                LockedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                LockedUntil = table.Column<DateTime>(type: "TEXT", nullable: true),
                Began_Agent = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                Began_ExportedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                Began_From = table.Column<string>(type: "TEXT", maxLength: 10, nullable: true),
                Began_ImportedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                Began_KnowsWhereItCameFrom = table.Column<bool>(type: "INTEGER", nullable: true),
                Began_Way = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Journeys", x => x.Id);
                table.ForeignKey(
                    name: "FK_Journeys_People_LockedById",
                    column: x => x.LockedById,
                    principalTable: "People",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Journeys_People_OwnerId",
                    column: x => x.OwnerId,
                    principalTable: "People",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Passkeys",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                PersonId = table.Column<Guid>(type: "TEXT", nullable: false),
                CredentialId = table.Column<byte[]>(type: "BLOB", maxLength: 1023, nullable: false),
                PublicKey = table.Column<byte[]>(type: "BLOB", nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                LastUsedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                SignCount = table.Column<uint>(type: "INTEGER", nullable: false),
                Transports = table.Column<string>(type: "TEXT", nullable: false),
                IsUserVerified = table.Column<bool>(type: "INTEGER", nullable: false),
                IsBackupEligible = table.Column<bool>(type: "INTEGER", nullable: false),
                IsBackedUp = table.Column<bool>(type: "INTEGER", nullable: false),
                AttestationObject = table.Column<byte[]>(type: "BLOB", nullable: false),
                ClientDataJson = table.Column<byte[]>(type: "BLOB", nullable: false),
                Aaguid = table.Column<byte[]>(type: "BLOB", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Passkeys", x => x.Id);
                table.ForeignKey(
                    name: "FK_Passkeys_People_PersonId",
                    column: x => x.PersonId,
                    principalTable: "People",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Sessions",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                PersonId = table.Column<Guid>(type: "TEXT", nullable: false),
                TokenHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                Device = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                LastSeenAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                ExpiresAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                HowSignedIn = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Sessions", x => x.Id);
                table.ForeignKey(
                    name: "FK_Sessions_People_PersonId",
                    column: x => x.PersonId,
                    principalTable: "People",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "SignInLinks",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                TokenHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                PersonId = table.Column<Guid>(type: "TEXT", nullable: false),
                Kind = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                CreatedById = table.Column<Guid>(type: "TEXT", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                ExpiresAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                UsedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SignInLinks", x => x.Id);
                table.ForeignKey(
                    name: "FK_SignInLinks_People_CreatedById",
                    column: x => x.CreatedById,
                    principalTable: "People",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_SignInLinks_People_PersonId",
                    column: x => x.PersonId,
                    principalTable: "People",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "JourneyReadings",
            columns: table => new
            {
                PersonId = table.Column<Guid>(type: "TEXT", nullable: false),
                JourneyId = table.Column<Guid>(type: "TEXT", nullable: false),
                ConceptId = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_JourneyReadings", x => new { x.JourneyId, x.PersonId });
                table.ForeignKey(
                    name: "FK_JourneyReadings_Journeys_JourneyId",
                    column: x => x.JourneyId,
                    principalTable: "Journeys",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_JourneyReadings_People_PersonId",
                    column: x => x.PersonId,
                    principalTable: "People",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "LooseTopics",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 60, nullable: false),
                NameKey = table.Column<string>(type: "TEXT", maxLength: 60, nullable: false),
                Why = table.Column<string>(type: "TEXT", maxLength: 80, nullable: true),
                PersonId = table.Column<Guid>(type: "TEXT", nullable: true),
                Reader = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                JourneyId = table.Column<Guid>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LooseTopics", x => x.Id);
                table.ForeignKey(
                    name: "FK_LooseTopics_Journeys_JourneyId",
                    column: x => x.JourneyId,
                    principalTable: "Journeys",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_LooseTopics_People_PersonId",
                    column: x => x.PersonId,
                    principalTable: "People",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Bridges",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                FromId = table.Column<int>(type: "INTEGER", nullable: false),
                PersonId = table.Column<Guid>(type: "TEXT", nullable: true),
                Reader = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                Reach = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                JourneyId = table.Column<Guid>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Bridges", x => x.Id);
                table.ForeignKey(
                    name: "FK_Bridges_Journeys_JourneyId",
                    column: x => x.JourneyId,
                    principalTable: "Journeys",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_Bridges_People_PersonId",
                    column: x => x.PersonId,
                    principalTable: "People",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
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
                OtherNames = table.Column<string>(type: "TEXT", nullable: false),
                Reader = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                ReaderId = table.Column<Guid>(type: "TEXT", nullable: true),
                AnchorSourceId = table.Column<string>(type: "TEXT", maxLength: 40, nullable: true),
                AnchorKey = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                BridgeId = table.Column<Guid>(type: "TEXT", nullable: true),
                HopLabel = table.Column<string>(type: "TEXT", maxLength: 60, nullable: true),
                LooseTopicId = table.Column<Guid>(type: "TEXT", nullable: true),
                SuggestedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                ExploredAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                OpenedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                JourneyId = table.Column<Guid>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Concepts", x => x.Id);
                table.ForeignKey(
                    name: "FK_Concepts_Bridges_BridgeId",
                    column: x => x.BridgeId,
                    principalTable: "Bridges",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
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
                table.ForeignKey(
                    name: "FK_Concepts_LooseTopics_LooseTopicId",
                    column: x => x.LooseTopicId,
                    principalTable: "LooseTopics",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_Concepts_People_ReaderId",
                    column: x => x.ReaderId,
                    principalTable: "People",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Chats",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                JourneyId = table.Column<Guid>(type: "TEXT", nullable: false),
                ConceptId = table.Column<int>(type: "INTEGER", nullable: false),
                PersonId = table.Column<Guid>(type: "TEXT", nullable: false),
                DrawOnSources = table.Column<bool>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Chats", x => x.Id);
                table.ForeignKey(
                    name: "FK_Chats_Concepts_ConceptId",
                    column: x => x.ConceptId,
                    principalTable: "Concepts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_Chats_Journeys_JourneyId",
                    column: x => x.JourneyId,
                    principalTable: "Journeys",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_Chats_People_PersonId",
                    column: x => x.PersonId,
                    principalTable: "People",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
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
            name: "JourneyLinks",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                FromJourneyId = table.Column<Guid>(type: "TEXT", nullable: false),
                FromConceptId = table.Column<int>(type: "INTEGER", nullable: false),
                ToJourneyId = table.Column<Guid>(type: "TEXT", nullable: false),
                PersonId = table.Column<Guid>(type: "TEXT", nullable: false),
                At = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_JourneyLinks", x => x.Id);
                table.ForeignKey(
                    name: "FK_JourneyLinks_Concepts_FromConceptId",
                    column: x => x.FromConceptId,
                    principalTable: "Concepts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_JourneyLinks_Journeys_FromJourneyId",
                    column: x => x.FromJourneyId,
                    principalTable: "Journeys",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_JourneyLinks_Journeys_ToJourneyId",
                    column: x => x.ToJourneyId,
                    principalTable: "Journeys",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_JourneyLinks_People_PersonId",
                    column: x => x.PersonId,
                    principalTable: "People",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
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
                PersonId = table.Column<Guid>(type: "TEXT", nullable: true),
                AgentTokenId = table.Column<Guid>(type: "TEXT", nullable: true),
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
                    name: "FK_ModelCalls_AgentTokens_AgentTokenId",
                    column: x => x.AgentTokenId,
                    principalTable: "AgentTokens",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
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
                table.ForeignKey(
                    name: "FK_ModelCalls_People_PersonId",
                    column: x => x.PersonId,
                    principalTable: "People",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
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
                Asset_Kind = table.Column<string>(type: "TEXT", maxLength: 20, nullable: true),
                Asset_MediaType = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                Asset_Title = table.Column<string>(type: "TEXT", nullable: true),
                Asset_Key = table.Column<string>(type: "TEXT", nullable: true),
                Asset_Url = table.Column<string>(type: "TEXT", nullable: true),
                Asset_Width = table.Column<int>(type: "INTEGER", nullable: true),
                Asset_Height = table.Column<int>(type: "INTEGER", nullable: true),
                Asset_Author = table.Column<string>(type: "TEXT", nullable: true),
                Asset_Licence = table.Column<string>(type: "TEXT", nullable: true),
                TopicId = table.Column<int>(type: "INTEGER", nullable: true),
                Visibility = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                AgentName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                AgentReaderId = table.Column<Guid>(type: "TEXT", nullable: true),
                AgentReader = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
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
                PersonId = table.Column<Guid>(type: "TEXT", nullable: false),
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
                table.ForeignKey(
                    name: "FK_Visits_People_PersonId",
                    column: x => x.PersonId,
                    principalTable: "People",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ChatEntries",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                Speaker = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                Text = table.Column<string>(type: "TEXT", nullable: false),
                At = table.Column<DateTime>(type: "TEXT", nullable: false),
                Model = table.Column<string>(type: "TEXT", nullable: true),
                Provider = table.Column<string>(type: "TEXT", nullable: true),
                Cited = table.Column<string>(type: "TEXT", nullable: true),
                ChatId = table.Column<int>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ChatEntries", x => x.Id);
                table.ForeignKey(
                    name: "FK_ChatEntries_Chats_ChatId",
                    column: x => x.ChatId,
                    principalTable: "Chats",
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
                PersonId = table.Column<Guid>(type: "TEXT", nullable: true),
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
                    name: "FK_Highlights_People_PersonId",
                    column: x => x.PersonId,
                    principalTable: "People",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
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
                Visibility = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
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
            name: "SectionMedia",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                SourceId = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                Kind = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                MediaType = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                Title = table.Column<string>(type: "TEXT", nullable: false),
                Key = table.Column<string>(type: "TEXT", nullable: false),
                Url = table.Column<string>(type: "TEXT", nullable: false),
                Width = table.Column<int>(type: "INTEGER", nullable: false),
                Height = table.Column<int>(type: "INTEGER", nullable: false),
                Author = table.Column<string>(type: "TEXT", nullable: true),
                Licence = table.Column<string>(type: "TEXT", nullable: false),
                SectionId = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SectionMedia", x => x.Id);
                table.ForeignKey(
                    name: "FK_SectionMedia_Sections_SectionId",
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

        migrationBuilder.InsertData(
            table: "People",
            columns: new[] { "Id", "CreatedAt", "DefaultSources", "Email", "EmailConfirmed", "InvitedById", "Name", "RemovedAt", "Role" },
            values: new object[] { new Guid("019b1a00-0000-7000-8000-000000000001"), new DateTime(2026, 12, 13, 0, 0, 0, 0, DateTimeKind.Utc), null, null, false, null, "", null, "Admin" });

        migrationBuilder.CreateIndex(
            name: "IX_AgentTokens_PersonId",
            table: "AgentTokens",
            column: "PersonId");

        migrationBuilder.CreateIndex(
            name: "IX_AgentTokens_TokenHash",
            table: "AgentTokens",
            column: "TokenHash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Bridges_FromId",
            table: "Bridges",
            column: "FromId");

        migrationBuilder.CreateIndex(
            name: "IX_Bridges_JourneyId",
            table: "Bridges",
            column: "JourneyId");

        migrationBuilder.CreateIndex(
            name: "IX_Bridges_PersonId",
            table: "Bridges",
            column: "PersonId");

        migrationBuilder.CreateIndex(
            name: "IX_ChatEntries_ChatId",
            table: "ChatEntries",
            column: "ChatId");

        migrationBuilder.CreateIndex(
            name: "IX_Chats_ConceptId_PersonId",
            table: "Chats",
            columns: new[] { "ConceptId", "PersonId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Chats_JourneyId_PersonId",
            table: "Chats",
            columns: new[] { "JourneyId", "PersonId" });

        migrationBuilder.CreateIndex(
            name: "IX_Chats_PersonId",
            table: "Chats",
            column: "PersonId");

        migrationBuilder.CreateIndex(
            name: "IX_Concepts_BridgeId",
            table: "Concepts",
            column: "BridgeId");

        migrationBuilder.CreateIndex(
            name: "IX_Concepts_ExploredOnce",
            table: "Concepts",
            columns: new[] { "JourneyId", "NameKey" },
            unique: true,
            filter: "ExploredAt IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Concepts_LooseTopicId",
            table: "Concepts",
            column: "LooseTopicId",
            unique: true,
            filter: "LooseTopicId IS NOT NULL");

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
            name: "IX_Concepts_ReaderId",
            table: "Concepts",
            column: "ReaderId");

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
            name: "IX_Highlights_PersonId",
            table: "Highlights",
            column: "PersonId");

        migrationBuilder.CreateIndex(
            name: "IX_Highlights_SectionId",
            table: "Highlights",
            column: "SectionId");

        migrationBuilder.CreateIndex(
            name: "IX_Highlights_TopicId",
            table: "Highlights",
            column: "TopicId");

        migrationBuilder.CreateIndex(
            name: "IX_Invites_CreatedById",
            table: "Invites",
            column: "CreatedById");

        migrationBuilder.CreateIndex(
            name: "IX_Invites_TokenHash",
            table: "Invites",
            column: "TokenHash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Invites_UsedById",
            table: "Invites",
            column: "UsedById");

        migrationBuilder.CreateIndex(
            name: "IX_JourneyLinks_FromConceptId",
            table: "JourneyLinks",
            column: "FromConceptId");

        migrationBuilder.CreateIndex(
            name: "IX_JourneyLinks_FromJourneyId",
            table: "JourneyLinks",
            column: "FromJourneyId");

        migrationBuilder.CreateIndex(
            name: "IX_JourneyLinks_PersonId",
            table: "JourneyLinks",
            column: "PersonId");

        migrationBuilder.CreateIndex(
            name: "IX_JourneyLinks_ToJourneyId",
            table: "JourneyLinks",
            column: "ToJourneyId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_JourneyReadings_PersonId",
            table: "JourneyReadings",
            column: "PersonId");

        migrationBuilder.CreateIndex(
            name: "IX_Journeys_LockedById",
            table: "Journeys",
            column: "LockedById");

        migrationBuilder.CreateIndex(
            name: "IX_Journeys_OwnerId_UpdatedAt",
            table: "Journeys",
            columns: new[] { "OwnerId", "UpdatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_Journeys_PublicToken",
            table: "Journeys",
            column: "PublicToken",
            unique: true,
            filter: "PublicToken IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Journeys_Sharing_UpdatedAt",
            table: "Journeys",
            columns: new[] { "Sharing", "UpdatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_LooseTopics_JourneyId",
            table: "LooseTopics",
            column: "JourneyId");

        migrationBuilder.CreateIndex(
            name: "IX_LooseTopics_PersonId",
            table: "LooseTopics",
            column: "PersonId");

        migrationBuilder.CreateIndex(
            name: "IX_ModelCalls_AgentTokenId",
            table: "ModelCalls",
            column: "AgentTokenId");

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
            name: "IX_ModelCalls_PersonId_At",
            table: "ModelCalls",
            columns: new[] { "PersonId", "At" });

        migrationBuilder.CreateIndex(
            name: "IX_Passages_SectionId_Number",
            table: "Passages",
            columns: new[] { "SectionId", "Number" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Passkeys_CredentialId",
            table: "Passkeys",
            column: "CredentialId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Passkeys_PersonId",
            table: "Passkeys",
            column: "PersonId");

        migrationBuilder.CreateIndex(
            name: "IX_People_Email",
            table: "People",
            column: "Email",
            unique: true,
            filter: "RemovedAt IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_People_InvitedById",
            table: "People",
            column: "InvitedById");

        migrationBuilder.CreateIndex(
            name: "IX_SectionMedia_SectionId",
            table: "SectionMedia",
            column: "SectionId");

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
            name: "IX_Sessions_PersonId",
            table: "Sessions",
            column: "PersonId");

        migrationBuilder.CreateIndex(
            name: "IX_Sessions_TokenHash",
            table: "Sessions",
            column: "TokenHash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_SignInLinks_CreatedById",
            table: "SignInLinks",
            column: "CreatedById");

        migrationBuilder.CreateIndex(
            name: "IX_SignInLinks_PersonId",
            table: "SignInLinks",
            column: "PersonId");

        migrationBuilder.CreateIndex(
            name: "IX_SignInLinks_TokenHash",
            table: "SignInLinks",
            column: "TokenHash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Visits_ConceptId",
            table: "Visits",
            column: "ConceptId");

        migrationBuilder.CreateIndex(
            name: "IX_Visits_JourneyId_PersonId",
            table: "Visits",
            columns: new[] { "JourneyId", "PersonId" });

        migrationBuilder.CreateIndex(
            name: "IX_Visits_PersonId",
            table: "Visits",
            column: "PersonId");

        migrationBuilder.AddForeignKey(
            name: "FK_Bridges_Concepts_FromId",
            table: "Bridges",
            column: "FromId",
            principalTable: "Concepts",
            principalColumn: "Id",
            onDelete: ReferentialAction.Cascade);

        migrationBuilder.Sql("""
            CREATE VIRTUAL TABLE ConceptSearch USING fts5(
                Name, OtherNames, Summary, Body, tokenize = "porter unicode61 tokenchars '+#'");
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE ConceptSearch;");

        migrationBuilder.DropForeignKey(
            name: "FK_Bridges_People_PersonId",
            table: "Bridges");

        migrationBuilder.DropForeignKey(
            name: "FK_Concepts_People_ReaderId",
            table: "Concepts");

        migrationBuilder.DropForeignKey(
            name: "FK_Journeys_People_LockedById",
            table: "Journeys");

        migrationBuilder.DropForeignKey(
            name: "FK_Journeys_People_OwnerId",
            table: "Journeys");

        migrationBuilder.DropForeignKey(
            name: "FK_LooseTopics_People_PersonId",
            table: "LooseTopics");

        migrationBuilder.DropForeignKey(
            name: "FK_Bridges_Concepts_FromId",
            table: "Bridges");

        migrationBuilder.DropTable(
            name: "ChatEntries");

        migrationBuilder.DropTable(
            name: "CrossLinks");

        migrationBuilder.DropTable(
            name: "Highlights");

        migrationBuilder.DropTable(
            name: "Invites");

        migrationBuilder.DropTable(
            name: "JourneyLinks");

        migrationBuilder.DropTable(
            name: "JourneyReadings");

        migrationBuilder.DropTable(
            name: "ModelCalls");

        migrationBuilder.DropTable(
            name: "Passages");

        migrationBuilder.DropTable(
            name: "Passkeys");

        migrationBuilder.DropTable(
            name: "SectionMedia");

        migrationBuilder.DropTable(
            name: "SectionSources");

        migrationBuilder.DropTable(
            name: "Sessions");

        migrationBuilder.DropTable(
            name: "SignInLinks");

        migrationBuilder.DropTable(
            name: "Visits");

        migrationBuilder.DropTable(
            name: "Chats");

        migrationBuilder.DropTable(
            name: "AgentTokens");

        migrationBuilder.DropTable(
            name: "Sections");

        migrationBuilder.DropTable(
            name: "People");

        migrationBuilder.DropTable(
            name: "Concepts");

        migrationBuilder.DropTable(
            name: "Bridges");

        migrationBuilder.DropTable(
            name: "LooseTopics");

        migrationBuilder.DropTable(
            name: "Journeys");
    }
}
