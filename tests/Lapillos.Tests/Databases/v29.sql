-- A version 29 database, for the tests: the tables as EF Core writes them (dotnet ef migrations script), then a few
-- rows. Kept as text, as the code that made a version goes away.
CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" TEXT NOT NULL CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY,
    "ProductVersion" TEXT NOT NULL
);

-- EF Core makes this table itself when it migrates, so a database it made has it.
CREATE TABLE "__EFMigrationsLock" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK___EFMigrationsLock" PRIMARY KEY,
    "Timestamp" TEXT NOT NULL
);

BEGIN TRANSACTION;
CREATE TABLE "People" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_People" PRIMARY KEY,
    "Name" TEXT NOT NULL,
    "Email" TEXT COLLATE "NOCASE" NULL,
    "EmailConfirmed" INTEGER NOT NULL,
    "Role" TEXT NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    "InvitedById" TEXT NULL,
    "RemovedAt" TEXT NULL,
    "DefaultSources" TEXT NULL,
    CONSTRAINT "FK_People_People_InvitedById" FOREIGN KEY ("InvitedById") REFERENCES "People" ("Id") ON DELETE RESTRICT
);

CREATE TABLE "AgentTokens" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_AgentTokens" PRIMARY KEY,
    "PersonId" TEXT NOT NULL,
    "Name" TEXT NOT NULL,
    "TokenHash" TEXT NOT NULL,
    "Access" TEXT NOT NULL,
    "IncludesPersonal" INTEGER NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    "ExpiresAt" TEXT NOT NULL,
    "LastUsedAt" TEXT NULL,
    CONSTRAINT "FK_AgentTokens_People_PersonId" FOREIGN KEY ("PersonId") REFERENCES "People" ("Id") ON DELETE CASCADE
);

CREATE TABLE "Invites" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_Invites" PRIMARY KEY,
    "TokenHash" TEXT NOT NULL,
    "Role" TEXT NOT NULL,
    "Email" TEXT COLLATE "NOCASE" NULL,
    "Note" TEXT NULL,
    "CreatedById" TEXT NULL,
    "CreatedAt" TEXT NOT NULL,
    "ExpiresAt" TEXT NOT NULL,
    "UsedAt" TEXT NULL,
    "UsedById" TEXT NULL,
    "RevokedAt" TEXT NULL,
    CONSTRAINT "FK_Invites_People_CreatedById" FOREIGN KEY ("CreatedById") REFERENCES "People" ("Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_Invites_People_UsedById" FOREIGN KEY ("UsedById") REFERENCES "People" ("Id") ON DELETE RESTRICT
);

CREATE TABLE "Journeys" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_Journeys" PRIMARY KEY,
    "OwnerId" TEXT NOT NULL,
    "StartedAt" TEXT NOT NULL,
    "UpdatedAt" TEXT NOT NULL,
    "Sources" TEXT NOT NULL,
    "Goal" TEXT NULL,
    "Subject" TEXT NULL,
    "Sharing" TEXT NOT NULL,
    "SharedAt" TEXT NULL,
    "PublicToken" TEXT NULL,
    "PublicSince" TEXT NULL,
    "ArchivedAt" TEXT NULL,
    "LockedById" TEXT NULL,
    "LockedAt" TEXT NULL,
    "LockedUntil" TEXT NULL,
    "Began_Agent" TEXT NULL,
    "Began_ExportedAt" TEXT NULL,
    "Began_From" TEXT NULL,
    "Began_ImportedAt" TEXT NULL,
    "Began_KnowsWhereItCameFrom" INTEGER NULL,
    "Began_Way" TEXT NOT NULL,
    CONSTRAINT "FK_Journeys_People_LockedById" FOREIGN KEY ("LockedById") REFERENCES "People" ("Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_Journeys_People_OwnerId" FOREIGN KEY ("OwnerId") REFERENCES "People" ("Id") ON DELETE RESTRICT
);

CREATE TABLE "Passkeys" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_Passkeys" PRIMARY KEY,
    "PersonId" TEXT NOT NULL,
    "CredentialId" BLOB NOT NULL,
    "PublicKey" BLOB NOT NULL,
    "Name" TEXT NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    "LastUsedAt" TEXT NULL,
    "SignCount" INTEGER NOT NULL,
    "Transports" TEXT NOT NULL,
    "IsUserVerified" INTEGER NOT NULL,
    "IsBackupEligible" INTEGER NOT NULL,
    "IsBackedUp" INTEGER NOT NULL,
    "AttestationObject" BLOB NOT NULL,
    "ClientDataJson" BLOB NOT NULL,
    "Aaguid" BLOB NULL,
    CONSTRAINT "FK_Passkeys_People_PersonId" FOREIGN KEY ("PersonId") REFERENCES "People" ("Id") ON DELETE CASCADE
);

CREATE TABLE "Sessions" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_Sessions" PRIMARY KEY,
    "PersonId" TEXT NOT NULL,
    "TokenHash" TEXT NOT NULL,
    "Device" TEXT NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    "LastSeenAt" TEXT NOT NULL,
    "ExpiresAt" TEXT NOT NULL,
    "HowSignedIn" TEXT NOT NULL,
    CONSTRAINT "FK_Sessions_People_PersonId" FOREIGN KEY ("PersonId") REFERENCES "People" ("Id") ON DELETE CASCADE
);

CREATE TABLE "SignInLinks" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_SignInLinks" PRIMARY KEY,
    "TokenHash" TEXT NOT NULL,
    "PersonId" TEXT NOT NULL,
    "Kind" TEXT NOT NULL,
    "CreatedById" TEXT NULL,
    "CreatedAt" TEXT NOT NULL,
    "ExpiresAt" TEXT NOT NULL,
    "UsedAt" TEXT NULL,
    CONSTRAINT "FK_SignInLinks_People_CreatedById" FOREIGN KEY ("CreatedById") REFERENCES "People" ("Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_SignInLinks_People_PersonId" FOREIGN KEY ("PersonId") REFERENCES "People" ("Id") ON DELETE CASCADE
);

CREATE TABLE "JourneyReadings" (
    "PersonId" TEXT NOT NULL,
    "JourneyId" TEXT NOT NULL,
    "ConceptId" INTEGER NOT NULL,
    CONSTRAINT "PK_JourneyReadings" PRIMARY KEY ("JourneyId", "PersonId"),
    CONSTRAINT "FK_JourneyReadings_Journeys_JourneyId" FOREIGN KEY ("JourneyId") REFERENCES "Journeys" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_JourneyReadings_People_PersonId" FOREIGN KEY ("PersonId") REFERENCES "People" ("Id") ON DELETE RESTRICT
);

CREATE TABLE "LooseTopics" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_LooseTopics" PRIMARY KEY,
    "Name" TEXT NOT NULL,
    "NameKey" TEXT NOT NULL,
    "Why" TEXT NULL,
    "PersonId" TEXT NULL,
    "Reader" TEXT NULL,
    "CreatedAt" TEXT NOT NULL,
    "JourneyId" TEXT NOT NULL,
    CONSTRAINT "FK_LooseTopics_Journeys_JourneyId" FOREIGN KEY ("JourneyId") REFERENCES "Journeys" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_LooseTopics_People_PersonId" FOREIGN KEY ("PersonId") REFERENCES "People" ("Id") ON DELETE RESTRICT
);

CREATE TABLE "Bridges" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_Bridges" PRIMARY KEY,
    "FromId" INTEGER NOT NULL,
    "PersonId" TEXT NULL,
    "Reader" TEXT NULL,
    "Reach" TEXT NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    "JourneyId" TEXT NOT NULL,
    CONSTRAINT "FK_Bridges_Journeys_JourneyId" FOREIGN KEY ("JourneyId") REFERENCES "Journeys" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_Bridges_People_PersonId" FOREIGN KEY ("PersonId") REFERENCES "People" ("Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_Bridges_Concepts_FromId" FOREIGN KEY ("FromId") REFERENCES "Concepts" ("Id") ON DELETE CASCADE
);

CREATE TABLE "Concepts" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Concepts" PRIMARY KEY AUTOINCREMENT,
    "Name" TEXT NOT NULL,
    "NameKey" TEXT NOT NULL,
    "Why" TEXT NOT NULL,
    "ParentId" INTEGER NULL,
    "Origin" TEXT NOT NULL,
    "Side" INTEGER NOT NULL,
    "Tone" INTEGER NOT NULL,
    "Summary" TEXT NOT NULL,
    "OtherNames" TEXT NOT NULL,
    "Reader" TEXT NULL,
    "ReaderId" TEXT NULL,
    "AnchorSourceId" TEXT NULL,
    "AnchorKey" TEXT NULL,
    "BridgeId" TEXT NULL,
    "HopLabel" TEXT NULL,
    "LooseTopicId" TEXT NULL,
    "SuggestedAt" TEXT NOT NULL,
    "ExploredAt" TEXT NULL,
    "OpenedAt" TEXT NULL,
    "JourneyId" TEXT NOT NULL,
    CONSTRAINT "FK_Concepts_Bridges_BridgeId" FOREIGN KEY ("BridgeId") REFERENCES "Bridges" ("Id") ON DELETE SET NULL,
    CONSTRAINT "FK_Concepts_Concepts_ParentId" FOREIGN KEY ("ParentId") REFERENCES "Concepts" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_Concepts_Journeys_JourneyId" FOREIGN KEY ("JourneyId") REFERENCES "Journeys" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_Concepts_LooseTopics_LooseTopicId" FOREIGN KEY ("LooseTopicId") REFERENCES "LooseTopics" ("Id"),
    CONSTRAINT "FK_Concepts_People_ReaderId" FOREIGN KEY ("ReaderId") REFERENCES "People" ("Id") ON DELETE RESTRICT
);

CREATE TABLE "Chats" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Chats" PRIMARY KEY AUTOINCREMENT,
    "JourneyId" TEXT NOT NULL,
    "ConceptId" INTEGER NOT NULL,
    "PersonId" TEXT NOT NULL,
    "DrawOnSources" INTEGER NOT NULL,
    CONSTRAINT "FK_Chats_Concepts_ConceptId" FOREIGN KEY ("ConceptId") REFERENCES "Concepts" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_Chats_Journeys_JourneyId" FOREIGN KEY ("JourneyId") REFERENCES "Journeys" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_Chats_People_PersonId" FOREIGN KEY ("PersonId") REFERENCES "People" ("Id") ON DELETE RESTRICT
);

CREATE TABLE "CrossLinks" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_CrossLinks" PRIMARY KEY AUTOINCREMENT,
    "FromId" INTEGER NOT NULL,
    "ToId" INTEGER NOT NULL,
    "Label" TEXT NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    "JourneyId" TEXT NOT NULL,
    CONSTRAINT "FK_CrossLinks_Concepts_FromId" FOREIGN KEY ("FromId") REFERENCES "Concepts" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_CrossLinks_Concepts_ToId" FOREIGN KEY ("ToId") REFERENCES "Concepts" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_CrossLinks_Journeys_JourneyId" FOREIGN KEY ("JourneyId") REFERENCES "Journeys" ("Id") ON DELETE CASCADE
);

CREATE TABLE "JourneyLinks" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_JourneyLinks" PRIMARY KEY AUTOINCREMENT,
    "FromJourneyId" TEXT NOT NULL,
    "FromConceptId" INTEGER NOT NULL,
    "ToJourneyId" TEXT NOT NULL,
    "PersonId" TEXT NOT NULL,
    "At" TEXT NOT NULL,
    CONSTRAINT "FK_JourneyLinks_Concepts_FromConceptId" FOREIGN KEY ("FromConceptId") REFERENCES "Concepts" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_JourneyLinks_Journeys_FromJourneyId" FOREIGN KEY ("FromJourneyId") REFERENCES "Journeys" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_JourneyLinks_Journeys_ToJourneyId" FOREIGN KEY ("ToJourneyId") REFERENCES "Journeys" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_JourneyLinks_People_PersonId" FOREIGN KEY ("PersonId") REFERENCES "People" ("Id") ON DELETE RESTRICT
);

CREATE TABLE "ModelCalls" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_ModelCalls" PRIMARY KEY AUTOINCREMENT,
    "At" TEXT NOT NULL,
    "Provider" TEXT NOT NULL,
    "Model" TEXT NOT NULL,
    "Kind" TEXT NULL,
    "JourneyId" TEXT NULL,
    "ConceptId" INTEGER NULL,
    "PersonId" TEXT NULL,
    "AgentTokenId" TEXT NULL,
    "InputTokens" INTEGER NOT NULL,
    "CachedInputTokens" INTEGER NOT NULL,
    "OutputTokens" INTEGER NOT NULL,
    "ReasoningTokens" INTEGER NOT NULL,
    "Cost" TEXT NULL,
    CONSTRAINT "FK_ModelCalls_AgentTokens_AgentTokenId" FOREIGN KEY ("AgentTokenId") REFERENCES "AgentTokens" ("Id") ON DELETE SET NULL,
    CONSTRAINT "FK_ModelCalls_Concepts_ConceptId" FOREIGN KEY ("ConceptId") REFERENCES "Concepts" ("Id") ON DELETE SET NULL,
    CONSTRAINT "FK_ModelCalls_Journeys_JourneyId" FOREIGN KEY ("JourneyId") REFERENCES "Journeys" ("Id") ON DELETE SET NULL,
    CONSTRAINT "FK_ModelCalls_People_PersonId" FOREIGN KEY ("PersonId") REFERENCES "People" ("Id") ON DELETE RESTRICT
);

CREATE TABLE "Sections" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Sections" PRIMARY KEY AUTOINCREMENT,
    "Position" INTEGER NOT NULL,
    "Text" TEXT NOT NULL,
    "Model" TEXT NOT NULL,
    "Provider" TEXT NULL,
    "Version" INTEGER NOT NULL,
    "WrittenAt" TEXT NOT NULL,
    "Asset_SourceId" TEXT NULL,
    "Asset_Kind" TEXT NULL,
    "Asset_MediaType" TEXT NULL,
    "Asset_Title" TEXT NULL,
    "Asset_Key" TEXT NULL,
    "Asset_Url" TEXT NULL,
    "Asset_Width" INTEGER NULL,
    "Asset_Height" INTEGER NULL,
    "Asset_Author" TEXT NULL,
    "Asset_Licence" TEXT NULL,
    "TopicId" INTEGER NULL,
    "Visibility" TEXT NOT NULL,
    "AgentName" TEXT NULL,
    "AgentReaderId" TEXT NULL,
    "AgentReader" TEXT NULL,
    "ConceptId" INTEGER NULL,
    "EarlierConceptId" INTEGER NULL,
    CONSTRAINT "CK_Sections_OneText" CHECK ((ConceptId IS NULL) <> (EarlierConceptId IS NULL)),
    CONSTRAINT "FK_Sections_Concepts_ConceptId" FOREIGN KEY ("ConceptId") REFERENCES "Concepts" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_Sections_Concepts_EarlierConceptId" FOREIGN KEY ("EarlierConceptId") REFERENCES "Concepts" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_Sections_Concepts_TopicId" FOREIGN KEY ("TopicId") REFERENCES "Concepts" ("Id") ON DELETE SET NULL
);

CREATE TABLE "Visits" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Visits" PRIMARY KEY AUTOINCREMENT,
    "ConceptId" INTEGER NOT NULL,
    "PersonId" TEXT NOT NULL,
    "At" TEXT NOT NULL,
    "JourneyId" TEXT NOT NULL,
    CONSTRAINT "FK_Visits_Concepts_ConceptId" FOREIGN KEY ("ConceptId") REFERENCES "Concepts" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_Visits_Journeys_JourneyId" FOREIGN KEY ("JourneyId") REFERENCES "Journeys" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_Visits_People_PersonId" FOREIGN KEY ("PersonId") REFERENCES "People" ("Id") ON DELETE RESTRICT
);

CREATE TABLE "ChatEntries" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_ChatEntries" PRIMARY KEY AUTOINCREMENT,
    "Speaker" TEXT NOT NULL,
    "Text" TEXT NOT NULL,
    "At" TEXT NOT NULL,
    "Model" TEXT NULL,
    "Provider" TEXT NULL,
    "Cited" TEXT NULL,
    "ChatId" INTEGER NULL,
    CONSTRAINT "FK_ChatEntries_Chats_ChatId" FOREIGN KEY ("ChatId") REFERENCES "Chats" ("Id") ON DELETE CASCADE
);

CREATE TABLE "Highlights" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Highlights" PRIMARY KEY AUTOINCREMENT,
    "Words" TEXT NOT NULL,
    "Start" INTEGER NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    "TopicId" INTEGER NOT NULL,
    "PersonId" TEXT NULL,
    "SectionId" INTEGER NOT NULL,
    CONSTRAINT "FK_Highlights_Concepts_TopicId" FOREIGN KEY ("TopicId") REFERENCES "Concepts" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_Highlights_People_PersonId" FOREIGN KEY ("PersonId") REFERENCES "People" ("Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_Highlights_Sections_SectionId" FOREIGN KEY ("SectionId") REFERENCES "Sections" ("Id") ON DELETE CASCADE
);

CREATE TABLE "Passages" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Passages" PRIMARY KEY AUTOINCREMENT,
    "Number" INTEGER NOT NULL,
    "SourceId" TEXT NOT NULL,
    "Title" TEXT NOT NULL,
    "Heading" TEXT NULL,
    "Text" TEXT NOT NULL,
    "Locator" TEXT NULL,
    "RetrievedAt" TEXT NOT NULL,
    "ItemKey" TEXT NULL,
    "Byline" TEXT NULL,
    "Handle" TEXT NULL,
    "Presentation" TEXT NOT NULL,
    "Visibility" TEXT NOT NULL,
    "SectionId" INTEGER NOT NULL,
    CONSTRAINT "FK_Passages_Sections_SectionId" FOREIGN KEY ("SectionId") REFERENCES "Sections" ("Id") ON DELETE CASCADE
);

CREATE TABLE "SectionMedia" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_SectionMedia" PRIMARY KEY AUTOINCREMENT,
    "SourceId" TEXT NOT NULL,
    "Kind" TEXT NOT NULL,
    "MediaType" TEXT NULL,
    "Title" TEXT NOT NULL,
    "Key" TEXT NOT NULL,
    "Url" TEXT NOT NULL,
    "Width" INTEGER NOT NULL,
    "Height" INTEGER NOT NULL,
    "Author" TEXT NULL,
    "Licence" TEXT NOT NULL,
    "SectionId" INTEGER NOT NULL,
    CONSTRAINT "FK_SectionMedia_Sections_SectionId" FOREIGN KEY ("SectionId") REFERENCES "Sections" ("Id") ON DELETE CASCADE
);

CREATE TABLE "SectionSources" (
    "SourceId" TEXT NOT NULL,
    "SectionId" INTEGER NOT NULL,
    "Use" TEXT NOT NULL,
    CONSTRAINT "PK_SectionSources" PRIMARY KEY ("SectionId", "SourceId"),
    CONSTRAINT "FK_SectionSources_Sections_SectionId" FOREIGN KEY ("SectionId") REFERENCES "Sections" ("Id") ON DELETE CASCADE
);

INSERT INTO "People" ("Id", "CreatedAt", "DefaultSources", "Email", "EmailConfirmed", "InvitedById", "Name", "RemovedAt", "Role")
VALUES ('019B1A00-0000-7000-8000-000000000001', '2026-12-13 00:00:00', NULL, NULL, 0, NULL, '', NULL, 'Admin');
SELECT changes();


CREATE INDEX "IX_AgentTokens_PersonId" ON "AgentTokens" ("PersonId");

CREATE UNIQUE INDEX "IX_AgentTokens_TokenHash" ON "AgentTokens" ("TokenHash");

CREATE INDEX "IX_Bridges_FromId" ON "Bridges" ("FromId");

CREATE INDEX "IX_Bridges_JourneyId" ON "Bridges" ("JourneyId");

CREATE INDEX "IX_Bridges_PersonId" ON "Bridges" ("PersonId");

CREATE INDEX "IX_ChatEntries_ChatId" ON "ChatEntries" ("ChatId");

CREATE UNIQUE INDEX "IX_Chats_ConceptId_PersonId" ON "Chats" ("ConceptId", "PersonId");

CREATE INDEX "IX_Chats_JourneyId_PersonId" ON "Chats" ("JourneyId", "PersonId");

CREATE INDEX "IX_Chats_PersonId" ON "Chats" ("PersonId");

CREATE INDEX "IX_Concepts_BridgeId" ON "Concepts" ("BridgeId");

CREATE UNIQUE INDEX "IX_Concepts_ExploredOnce" ON "Concepts" ("JourneyId", "NameKey") WHERE ExploredAt IS NOT NULL;

CREATE UNIQUE INDEX "IX_Concepts_LooseTopicId" ON "Concepts" ("LooseTopicId") WHERE LooseTopicId IS NOT NULL;

CREATE UNIQUE INDEX "IX_Concepts_OneRoot" ON "Concepts" ("JourneyId") WHERE ParentId IS NULL;

CREATE INDEX "IX_Concepts_ParentId" ON "Concepts" ("ParentId");

CREATE INDEX "IX_Concepts_ReaderId" ON "Concepts" ("ReaderId");

CREATE UNIQUE INDEX "IX_CrossLinks_FromId_ToId" ON "CrossLinks" ("FromId", "ToId");

CREATE INDEX "IX_CrossLinks_JourneyId" ON "CrossLinks" ("JourneyId");

CREATE INDEX "IX_CrossLinks_ToId" ON "CrossLinks" ("ToId");

CREATE INDEX "IX_Highlights_PersonId" ON "Highlights" ("PersonId");

CREATE INDEX "IX_Highlights_SectionId" ON "Highlights" ("SectionId");

CREATE INDEX "IX_Highlights_TopicId" ON "Highlights" ("TopicId");

CREATE INDEX "IX_Invites_CreatedById" ON "Invites" ("CreatedById");

CREATE UNIQUE INDEX "IX_Invites_TokenHash" ON "Invites" ("TokenHash");

CREATE INDEX "IX_Invites_UsedById" ON "Invites" ("UsedById");

CREATE INDEX "IX_JourneyLinks_FromConceptId" ON "JourneyLinks" ("FromConceptId");

CREATE INDEX "IX_JourneyLinks_FromJourneyId" ON "JourneyLinks" ("FromJourneyId");

CREATE INDEX "IX_JourneyLinks_PersonId" ON "JourneyLinks" ("PersonId");

CREATE UNIQUE INDEX "IX_JourneyLinks_ToJourneyId" ON "JourneyLinks" ("ToJourneyId");

CREATE INDEX "IX_JourneyReadings_PersonId" ON "JourneyReadings" ("PersonId");

CREATE INDEX "IX_Journeys_LockedById" ON "Journeys" ("LockedById");

CREATE INDEX "IX_Journeys_OwnerId_UpdatedAt" ON "Journeys" ("OwnerId", "UpdatedAt");

CREATE UNIQUE INDEX "IX_Journeys_PublicToken" ON "Journeys" ("PublicToken") WHERE PublicToken IS NOT NULL;

CREATE INDEX "IX_Journeys_Sharing_UpdatedAt" ON "Journeys" ("Sharing", "UpdatedAt");

CREATE INDEX "IX_LooseTopics_JourneyId" ON "LooseTopics" ("JourneyId");

CREATE INDEX "IX_LooseTopics_PersonId" ON "LooseTopics" ("PersonId");

CREATE INDEX "IX_ModelCalls_AgentTokenId" ON "ModelCalls" ("AgentTokenId");

CREATE INDEX "IX_ModelCalls_At" ON "ModelCalls" ("At");

CREATE INDEX "IX_ModelCalls_ConceptId" ON "ModelCalls" ("ConceptId");

CREATE INDEX "IX_ModelCalls_JourneyId" ON "ModelCalls" ("JourneyId");

CREATE INDEX "IX_ModelCalls_PersonId_At" ON "ModelCalls" ("PersonId", "At");

CREATE UNIQUE INDEX "IX_Passages_SectionId_Number" ON "Passages" ("SectionId", "Number");

CREATE UNIQUE INDEX "IX_Passkeys_CredentialId" ON "Passkeys" ("CredentialId");

CREATE INDEX "IX_Passkeys_PersonId" ON "Passkeys" ("PersonId");

CREATE UNIQUE INDEX "IX_People_Email" ON "People" ("Email") WHERE RemovedAt IS NULL;

CREATE INDEX "IX_People_InvitedById" ON "People" ("InvitedById");

CREATE INDEX "IX_SectionMedia_SectionId" ON "SectionMedia" ("SectionId");

CREATE UNIQUE INDEX "IX_Sections_ConceptId_Position" ON "Sections" ("ConceptId", "Position");

CREATE UNIQUE INDEX "IX_Sections_EarlierConceptId_Version_Position" ON "Sections" ("EarlierConceptId", "Version", "Position");

CREATE INDEX "IX_Sections_TopicId" ON "Sections" ("TopicId");

CREATE INDEX "IX_Sessions_PersonId" ON "Sessions" ("PersonId");

CREATE UNIQUE INDEX "IX_Sessions_TokenHash" ON "Sessions" ("TokenHash");

CREATE INDEX "IX_SignInLinks_CreatedById" ON "SignInLinks" ("CreatedById");

CREATE INDEX "IX_SignInLinks_PersonId" ON "SignInLinks" ("PersonId");

CREATE UNIQUE INDEX "IX_SignInLinks_TokenHash" ON "SignInLinks" ("TokenHash");

CREATE INDEX "IX_Visits_ConceptId" ON "Visits" ("ConceptId");

CREATE INDEX "IX_Visits_JourneyId_PersonId" ON "Visits" ("JourneyId", "PersonId");

CREATE INDEX "IX_Visits_PersonId" ON "Visits" ("PersonId");

CREATE VIRTUAL TABLE ConceptSearch USING fts5(
    Name, OtherNames, Summary, Body, tokenize = "porter unicode61 tokenchars '+#'");

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261216012159_CreateJourneys', '11.0.1');

COMMIT;

BEGIN TRANSACTION;
ALTER TABLE "Bridges" ADD "ToId" INTEGER NULL;

ALTER TABLE "Bridges" ADD "Why" TEXT NULL;

CREATE INDEX "IX_Bridges_ToId" ON "Bridges" ("ToId");

CREATE TABLE "ef_temp_Bridges" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_Bridges" PRIMARY KEY,
    "CreatedAt" TEXT NOT NULL,
    "FromId" INTEGER NOT NULL,
    "JourneyId" TEXT NOT NULL,
    "PersonId" TEXT NULL,
    "Reach" TEXT NOT NULL,
    "Reader" TEXT NULL,
    "ToId" INTEGER NULL,
    "Why" TEXT NULL,
    CONSTRAINT "FK_Bridges_Concepts_FromId" FOREIGN KEY ("FromId") REFERENCES "Concepts" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_Bridges_Concepts_ToId" FOREIGN KEY ("ToId") REFERENCES "Concepts" ("Id") ON DELETE SET NULL,
    CONSTRAINT "FK_Bridges_Journeys_JourneyId" FOREIGN KEY ("JourneyId") REFERENCES "Journeys" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_Bridges_People_PersonId" FOREIGN KEY ("PersonId") REFERENCES "People" ("Id") ON DELETE RESTRICT
);

INSERT INTO "ef_temp_Bridges" ("Id", "CreatedAt", "FromId", "JourneyId", "PersonId", "Reach", "Reader", "ToId", "Why")
SELECT "Id", "CreatedAt", "FromId", "JourneyId", "PersonId", "Reach", "Reader", "ToId", "Why"
FROM "Bridges";

COMMIT;

PRAGMA foreign_keys = 0;

BEGIN TRANSACTION;
DROP TABLE "Bridges";

ALTER TABLE "ef_temp_Bridges" RENAME TO "Bridges";

COMMIT;

PRAGMA foreign_keys = 1;

BEGIN TRANSACTION;
CREATE INDEX "IX_Bridges_FromId" ON "Bridges" ("FromId");

CREATE INDEX "IX_Bridges_JourneyId" ON "Bridges" ("JourneyId");

CREATE INDEX "IX_Bridges_PersonId" ON "Bridges" ("PersonId");

CREATE INDEX "IX_Bridges_ToId" ON "Bridges" ("ToId");

COMMIT;

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261216032134_BridgesBetweenConcepts', '11.0.1');

PRAGMA user_version = 29;

-- A few rows standing for a journey with a Bridge, as version 29 keeps them: Lava explored, a Bridge from it to the
-- Loose topic Giant's Causeway, through the stone Basalt,
-- and a Bridge between two Concepts, from Lava to Pumice through Obsidian, with the reader's steer.
BEGIN TRANSACTION;
-- A Bridge and its stones point at each other, so the keys are checked once all are in.
PRAGMA defer_foreign_keys = ON;
INSERT INTO "Journeys" ("Id", "OwnerId", "StartedAt", "UpdatedAt", "Sources", "Sharing", "Began_Way")
VALUES ('0E3A4F1C-6B2D-4E8A-9C11-2B7F00000001', '019B1A00-0000-7000-8000-000000000001', '2026-12-16 03:00:00', '2026-12-16 03:00:00', '[]', 'Private', 'Home');
INSERT INTO "Bridges" ("Id", "CreatedAt", "FromId", "JourneyId", "PersonId", "Reach", "Reader")
VALUES ('5A1D0E2B-0000-4000-8000-000000000001', '2026-12-16 03:00:00', 1, '0E3A4F1C-6B2D-4E8A-9C11-2B7F00000001', '019B1A00-0000-7000-8000-000000000001', 'Middling', 'Ada');
INSERT INTO "LooseTopics" ("Id", "Name", "NameKey", "Why", "PersonId", "Reader", "CreatedAt", "JourneyId")
VALUES ('7C3E9F40-0000-4000-8000-000000000001', 'Giant''s Causeway', 'giant''s causeway', NULL, '019B1A00-0000-7000-8000-000000000001', 'Ada', '2026-12-16 03:00:00', '0E3A4F1C-6B2D-4E8A-9C11-2B7F00000001');
INSERT INTO "Concepts" ("Id", "Name", "NameKey", "Why", "ParentId", "Origin", "Side", "Tone", "Summary", "OtherNames",
    "BridgeId", "HopLabel", "LooseTopicId", "SuggestedAt", "ExploredAt", "JourneyId")
VALUES
    (1, 'Lava', 'lava', '', NULL, 'Start', 0, 0, 'Molten rock.', '[]', NULL, NULL, NULL, '2026-12-16 03:00:00', '2026-12-16 03:00:00', '0E3A4F1C-6B2D-4E8A-9C11-2B7F00000001'),
    (2, 'Basalt', 'basalt', '', 1, 'Bridge', 0, 0, '', '[]', '5A1D0E2B-0000-4000-8000-000000000001',
        'Lava cools into', NULL, '2026-12-16 03:00:00', NULL, '0E3A4F1C-6B2D-4E8A-9C11-2B7F00000001'),
    (3, 'Giant''s Causeway', 'giant''s causeway', '', 2, 'Loose', 0, 0, '', '[]', '5A1D0E2B-0000-4000-8000-000000000001',
        'Basalt cools into columns of', '7C3E9F40-0000-4000-8000-000000000001', '2026-12-16 03:00:00', NULL, '0E3A4F1C-6B2D-4E8A-9C11-2B7F00000001');
INSERT INTO "Bridges" ("Id", "CreatedAt", "FromId", "JourneyId", "PersonId", "Reach", "Reader", "ToId", "Why")
VALUES ('5A1D0E2B-0000-4000-8000-000000000002', '2026-12-16 03:00:00', 1, '0E3A4F1C-6B2D-4E8A-9C11-2B7F00000001', '019B1A00-0000-7000-8000-000000000001', 'Close', 'Ada', 4, 'By way of volcanic glass');
INSERT INTO "Concepts" ("Id", "Name", "NameKey", "Why", "ParentId", "Origin", "Side", "Tone", "Summary", "OtherNames",
    "BridgeId", "HopLabel", "LooseTopicId", "SuggestedAt", "ExploredAt", "JourneyId")
VALUES
    (4, 'Pumice', 'pumice', '', 1, 'Suggested', 0, 0, 'Frothy volcanic glass.', '[]', NULL, NULL, NULL, '2026-12-16 03:00:00', '2026-12-16 03:00:00', '0E3A4F1C-6B2D-4E8A-9C11-2B7F00000001'),
    (5, 'Obsidian', 'obsidian', '', 1, 'Bridge', 0, 0, '', '[]', '5A1D0E2B-0000-4000-8000-000000000002',
        'Lava quenched fast becomes', NULL, '2026-12-16 03:00:00', NULL, '0E3A4F1C-6B2D-4E8A-9C11-2B7F00000001');
INSERT INTO "CrossLinks" ("FromId", "ToId", "Label", "CreatedAt", "JourneyId")
VALUES (5, 4, 'Obsidian froths into', '2026-12-16 03:00:00', '0E3A4F1C-6B2D-4E8A-9C11-2B7F00000001');
COMMIT;
