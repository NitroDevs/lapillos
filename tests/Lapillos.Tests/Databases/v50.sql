-- A Lapillos database of version 50, for the upgrade tests (DatabaseVersionTests). Made by upgrading the one before; check the rows of any new
-- table, and add a few if it has none.
PRAGMA user_version = 50;

CREATE TABLE "__EFMigrationsLock" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK___EFMigrationsLock" PRIMARY KEY,
    "Timestamp" TEXT NOT NULL
);

CREATE TABLE "__EFMigrationsHistory" (
    "MigrationId" TEXT NOT NULL CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY,
    "ProductVersion" TEXT NOT NULL
);

CREATE TABLE "People" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_People" PRIMARY KEY,
    "Name" TEXT NOT NULL,
    "Email" TEXT COLLATE "NOCASE" NULL,
    "EmailConfirmed" INTEGER NOT NULL,
    "Role" TEXT NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    "InvitedById" TEXT NULL,
    "RemovedAt" TEXT NULL,
    "DefaultSources" TEXT NULL, "AutomaticDiagramExtraction" INTEGER NOT NULL DEFAULT 0,
    CONSTRAINT "FK_People_People_InvitedById" FOREIGN KEY ("InvitedById") REFERENCES "People" ("Id") ON DELETE RESTRICT
);

CREATE TABLE "AgentTokens" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_AgentTokens" PRIMARY KEY,
    "PersonId" TEXT NOT NULL,
    "Name" TEXT NOT NULL,
    "TokenHash" TEXT NOT NULL,
    "Access" TEXT NOT NULL,
    "OwnSources" INTEGER NOT NULL,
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
    "Began_Way" TEXT NOT NULL, "ListedAt" TEXT NULL, "ListedToken" TEXT NULL,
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
    "JourneyId" TEXT NOT NULL, "MergedNames" TEXT NOT NULL DEFAULT '[]', "WikipediaLinked" INTEGER NULL, "HopEvidence" TEXT NULL,
    CONSTRAINT "FK_Concepts_Bridges_BridgeId" FOREIGN KEY ("BridgeId") REFERENCES "Bridges" ("Id") ON DELETE SET NULL,
    CONSTRAINT "FK_Concepts_Concepts_ParentId" FOREIGN KEY ("ParentId") REFERENCES "Concepts" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_Concepts_Journeys_JourneyId" FOREIGN KEY ("JourneyId") REFERENCES "Journeys" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_Concepts_LooseTopics_LooseTopicId" FOREIGN KEY ("LooseTopicId") REFERENCES "LooseTopics" ("Id"),
    CONSTRAINT "FK_Concepts_People_ReaderId" FOREIGN KEY ("ReaderId") REFERENCES "People" ("Id") ON DELETE RESTRICT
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
    "ChatId" INTEGER NULL, "LeftOut" INTEGER NOT NULL DEFAULT 0, "Suggested" TEXT NULL,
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

CREATE INDEX "IX_AgentTokens_PersonId" ON "AgentTokens" ("PersonId");

CREATE UNIQUE INDEX "IX_AgentTokens_TokenHash" ON "AgentTokens" ("TokenHash");

CREATE INDEX "IX_ChatEntries_ChatId" ON "ChatEntries" ("ChatId");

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

CREATE INDEX "IX_ModelCalls_AgentTokenId" ON "ModelCalls" ("AgentTokenId");

CREATE INDEX "IX_ModelCalls_At" ON "ModelCalls" ("At");

CREATE INDEX "IX_ModelCalls_ConceptId" ON "ModelCalls" ("ConceptId");

CREATE INDEX "IX_ModelCalls_JourneyId" ON "ModelCalls" ("JourneyId");

CREATE INDEX "IX_ModelCalls_PersonId_At" ON "ModelCalls" ("PersonId", "At");

CREATE UNIQUE INDEX "IX_Passkeys_CredentialId" ON "Passkeys" ("CredentialId");

CREATE INDEX "IX_Passkeys_PersonId" ON "Passkeys" ("PersonId");

CREATE UNIQUE INDEX "IX_People_Email" ON "People" ("Email") WHERE RemovedAt IS NULL;

CREATE INDEX "IX_People_InvitedById" ON "People" ("InvitedById");

CREATE INDEX "IX_SectionMedia_SectionId" ON "SectionMedia" ("SectionId");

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

CREATE TABLE "Bridges" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_Bridges" PRIMARY KEY,
    "CreatedAt" TEXT NOT NULL,
    "FromId" INTEGER NOT NULL,
    "JourneyId" TEXT NOT NULL,
    "PersonId" TEXT NULL,
    "Reach" TEXT NOT NULL,
    "Reader" TEXT NULL,
    "ToId" INTEGER NULL,
    "Why" TEXT NULL, "ClosingWikipediaLinked" INTEGER NULL, "ClosingEvidence" TEXT NULL,
    CONSTRAINT "FK_Bridges_Concepts_FromId" FOREIGN KEY ("FromId") REFERENCES "Concepts" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_Bridges_Concepts_ToId" FOREIGN KEY ("ToId") REFERENCES "Concepts" ("Id") ON DELETE SET NULL,
    CONSTRAINT "FK_Bridges_Journeys_JourneyId" FOREIGN KEY ("JourneyId") REFERENCES "Journeys" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_Bridges_People_PersonId" FOREIGN KEY ("PersonId") REFERENCES "People" ("Id") ON DELETE RESTRICT
);

CREATE INDEX "IX_Bridges_FromId" ON "Bridges" ("FromId");

CREATE INDEX "IX_Bridges_JourneyId" ON "Bridges" ("JourneyId");

CREATE INDEX "IX_Bridges_PersonId" ON "Bridges" ("PersonId");

CREATE INDEX "IX_Bridges_ToId" ON "Bridges" ("ToId");

CREATE TABLE "Associations" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Associations" PRIMARY KEY AUTOINCREMENT,
    "AssetId" TEXT NOT NULL,
    "ConceptId" INTEGER NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    CONSTRAINT "FK_Associations_Concepts_ConceptId" FOREIGN KEY ("ConceptId") REFERENCES "Concepts" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_Associations_JourneyAssets_AssetId" FOREIGN KEY ("AssetId") REFERENCES "JourneyAssets" ("Id") ON DELETE CASCADE
);

CREATE UNIQUE INDEX "IX_Associations_AssetId_ConceptId" ON "Associations" ("AssetId", "ConceptId");

CREATE INDEX "IX_Associations_ConceptId" ON "Associations" ("ConceptId");

CREATE TABLE "LinkedPages" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LinkedPages" PRIMARY KEY AUTOINCREMENT,
    "Url" TEXT NOT NULL,
    "Title" TEXT NOT NULL,
    "PersonId" TEXT NULL,
    "Reader" TEXT NULL,
    "AddedAt" TEXT NOT NULL,
    "ConceptId" INTEGER NOT NULL,
    CONSTRAINT "FK_LinkedPages_Concepts_ConceptId" FOREIGN KEY ("ConceptId") REFERENCES "Concepts" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_LinkedPages_People_PersonId" FOREIGN KEY ("PersonId") REFERENCES "People" ("Id") ON DELETE RESTRICT
);

CREATE UNIQUE INDEX "IX_LinkedPages_ConceptId_Url" ON "LinkedPages" ("ConceptId", "Url");

CREATE INDEX "IX_LinkedPages_PersonId" ON "LinkedPages" ("PersonId");

CREATE TABLE "Chats" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Chats" PRIMARY KEY AUTOINCREMENT,
    "ConceptId" INTEGER NULL,
    "DrawOnSources" INTEGER NOT NULL,
    "JourneyId" TEXT NOT NULL,
    "PersonId" TEXT NOT NULL,
    CONSTRAINT "FK_Chats_Concepts_ConceptId" FOREIGN KEY ("ConceptId") REFERENCES "Concepts" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_Chats_Journeys_JourneyId" FOREIGN KEY ("JourneyId") REFERENCES "Journeys" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_Chats_People_PersonId" FOREIGN KEY ("PersonId") REFERENCES "People" ("Id") ON DELETE RESTRICT
);

CREATE TABLE "LooseTopics" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_LooseTopics" PRIMARY KEY,
    "CreatedAt" TEXT NOT NULL,
    "FromReplyId" INTEGER NULL,
    "JourneyId" TEXT NOT NULL,
    "Name" TEXT NOT NULL,
    "NameKey" TEXT NOT NULL,
    "PersonId" TEXT NULL,
    "Reader" TEXT NULL,
    "Why" TEXT NULL,
    CONSTRAINT "FK_LooseTopics_ChatEntries_FromReplyId" FOREIGN KEY ("FromReplyId") REFERENCES "ChatEntries" ("Id") ON DELETE SET NULL,
    CONSTRAINT "FK_LooseTopics_Journeys_JourneyId" FOREIGN KEY ("JourneyId") REFERENCES "Journeys" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_LooseTopics_People_PersonId" FOREIGN KEY ("PersonId") REFERENCES "People" ("Id") ON DELETE RESTRICT
);

CREATE UNIQUE INDEX "IX_Chats_ConceptId_PersonId" ON "Chats" ("ConceptId", "PersonId");

CREATE INDEX "IX_Chats_JourneyId_PersonId" ON "Chats" ("JourneyId", "PersonId");

CREATE INDEX "IX_Chats_PersonId" ON "Chats" ("PersonId");

CREATE UNIQUE INDEX "IX_Chats_WholeJourney" ON "Chats" ("JourneyId", "PersonId") WHERE ConceptId IS NULL;

CREATE INDEX "IX_LooseTopics_FromReplyId" ON "LooseTopics" ("FromReplyId");

CREATE INDEX "IX_LooseTopics_JourneyId" ON "LooseTopics" ("JourneyId");

CREATE INDEX "IX_LooseTopics_PersonId" ON "LooseTopics" ("PersonId");

CREATE UNIQUE INDEX "IX_Journeys_ListedToken" ON "Journeys" ("ListedToken") WHERE ListedToken IS NOT NULL;

CREATE TABLE "JourneyPlans" (
    "JourneyId" TEXT NOT NULL CONSTRAINT "PK_JourneyPlans" PRIMARY KEY,
    "State" TEXT NOT NULL,
    "FinishedAt" TEXT NULL,
    CONSTRAINT "FK_JourneyPlans_Journeys_JourneyId" FOREIGN KEY ("JourneyId") REFERENCES "Journeys" ("Id") ON DELETE CASCADE
);

CREATE TABLE "Eras" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Eras" PRIMARY KEY AUTOINCREMENT,
    "Name" TEXT NOT NULL,
    "Date" TEXT NOT NULL,
    "ConceptId" INTEGER NULL,
    "AgentName" TEXT NULL,
    "AgentReaderId" TEXT NULL,
    "AgentReader" TEXT NULL,
    "Model" TEXT NULL,
    "WrittenAt" TEXT NOT NULL,
    "JourneyId" TEXT NOT NULL,
    CONSTRAINT "FK_Eras_Concepts_ConceptId" FOREIGN KEY ("ConceptId") REFERENCES "Concepts" ("Id") ON DELETE SET NULL,
    CONSTRAINT "FK_Eras_Journeys_JourneyId" FOREIGN KEY ("JourneyId") REFERENCES "Journeys" ("Id") ON DELETE CASCADE
);

CREATE INDEX "IX_Eras_ConceptId" ON "Eras" ("ConceptId");

CREATE INDEX "IX_Eras_JourneyId" ON "Eras" ("JourneyId");

CREATE TABLE "RuntimeSettings" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_RuntimeSettings" PRIMARY KEY AUTOINCREMENT,
    "BridgeChecks" TEXT NOT NULL,
    "ChangedBy" TEXT NOT NULL,
    "ChangedAt" TEXT NOT NULL
);

CREATE TABLE "Asks" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_Asks" PRIMARY KEY,
    "Seq" INTEGER NOT NULL,
    "PersonId" TEXT NOT NULL,
    "Kind" TEXT NOT NULL,
    "JourneyId" TEXT NOT NULL,
    "ConceptIds" TEXT NOT NULL,
    "State" TEXT NOT NULL,
    "AskedAt" TEXT NOT NULL,
    "WaitingSince" TEXT NOT NULL,
    "TokenId" TEXT NULL,
    "By" TEXT NULL,
    "Note" TEXT NULL,
    "Done" INTEGER NULL,
    "Of" INTEGER NULL,
    "HeardAt" TEXT NULL,
    "EndedAt" TEXT NULL, "Documents" TEXT NULL, "Words" TEXT NULL, "WrittenAt" TEXT NULL, "SectionId" INTEGER NULL, "Start" INTEGER NULL, "TopicId" INTEGER NULL, "BridgeId" TEXT NULL, "LooseTopicId" TEXT NULL, "Reach" TEXT NULL, "ReplacingId" TEXT NULL,
    CONSTRAINT "FK_Asks_AgentTokens_TokenId" FOREIGN KEY ("TokenId") REFERENCES "AgentTokens" ("Id") ON DELETE SET NULL,
    CONSTRAINT "FK_Asks_Journeys_JourneyId" FOREIGN KEY ("JourneyId") REFERENCES "Journeys" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_Asks_People_PersonId" FOREIGN KEY ("PersonId") REFERENCES "People" ("Id") ON DELETE CASCADE
);

CREATE INDEX "IX_Asks_JourneyId" ON "Asks" ("JourneyId");

CREATE INDEX "IX_Asks_PersonId" ON "Asks" ("PersonId");

CREATE INDEX "IX_Asks_TokenId" ON "Asks" ("TokenId");

CREATE TABLE "Sections" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Sections" PRIMARY KEY AUTOINCREMENT,
    "AgentName" TEXT NULL,
    "AgentReader" TEXT NULL,
    "AgentReaderId" TEXT NULL,
    "Asset_Author" TEXT NULL,
    "Asset_Height" INTEGER NULL,
    "Asset_Key" TEXT NULL,
    "Asset_Kind" TEXT NULL,
    "Asset_Licence" TEXT NULL,
    "Asset_MediaType" TEXT NULL,
    "Asset_SourceId" TEXT NULL,
    "Asset_Title" TEXT NULL,
    "Asset_Url" TEXT NULL,
    "Asset_Width" INTEGER NULL,
    "CarriedFromId" INTEGER NULL,
    "ConceptId" INTEGER NULL,
    "EarlierConceptId" INTEGER NULL,
    "Model" TEXT NOT NULL,
    "Position" INTEGER NOT NULL,
    "Provider" TEXT NULL,
    "Text" TEXT NOT NULL,
    "TopicId" INTEGER NULL,
    "Version" INTEGER NOT NULL,
    "WrittenAt" TEXT NOT NULL,
    CONSTRAINT "CK_Sections_OneText" CHECK ((ConceptId IS NULL) <> (EarlierConceptId IS NULL)),
    CONSTRAINT "FK_Sections_Concepts_ConceptId" FOREIGN KEY ("ConceptId") REFERENCES "Concepts" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_Sections_Concepts_EarlierConceptId" FOREIGN KEY ("EarlierConceptId") REFERENCES "Concepts" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_Sections_Concepts_TopicId" FOREIGN KEY ("TopicId") REFERENCES "Concepts" ("Id") ON DELETE SET NULL
);

CREATE TABLE "Passages" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Passages" PRIMARY KEY AUTOINCREMENT,
    "Byline" TEXT NULL,
    "Handle" TEXT NULL,
    "Heading" TEXT NULL,
    "ItemKey" TEXT NULL,
    "Locator" TEXT NULL,
    "Number" INTEGER NOT NULL,
    "Paraphrased" INTEGER NOT NULL,
    "Presentation" TEXT NOT NULL,
    "RetrievedAt" TEXT NOT NULL,
    "SectionId" INTEGER NOT NULL,
    "SourceId" TEXT NOT NULL,
    "Text" TEXT NOT NULL,
    "Title" TEXT NOT NULL,
    CONSTRAINT "FK_Passages_Sections_SectionId" FOREIGN KEY ("SectionId") REFERENCES "Sections" ("Id") ON DELETE CASCADE
);

CREATE TABLE "JourneyAssets" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_JourneyAssets" PRIMARY KEY,
    "AddedAt" TEXT NOT NULL,
    "AgentName" TEXT NULL,
    "FromAgent" TEXT NULL,
    "FromAt" INTEGER NULL,
    "FromConceptId" INTEGER NULL,
    "FromConceptName" TEXT NULL,
    "FromModel" TEXT NULL,
    "FromProvider" TEXT NULL,
    "FromSectionId" INTEGER NULL,
    "FromVersion" INTEGER NULL,
    "FromWrittenAt" TEXT NULL,
    "Height" INTEGER NOT NULL,
    "JourneyId" TEXT NOT NULL,
    "Kind" TEXT NOT NULL,
    "MapGooglePlaceId" TEXT NULL,
    "MapLatitude" REAL NULL,
    "MapLongitude" REAL NULL,
    "MapPlace" TEXT NULL,
    "MapZoom" INTEGER NULL,
    "MediaType" TEXT NOT NULL,
    "Origin" TEXT NOT NULL,
    "PersonId" TEXT NOT NULL,
    "Reader" TEXT NULL,
    "Sha256" TEXT NOT NULL,
    "Size" INTEGER NOT NULL,
    "Text" TEXT NULL,
    "Title" TEXT NOT NULL,
    "Width" INTEGER NOT NULL,
    CONSTRAINT "FK_JourneyAssets_Concepts_FromConceptId" FOREIGN KEY ("FromConceptId") REFERENCES "Concepts" ("Id") ON DELETE SET NULL,
    CONSTRAINT "FK_JourneyAssets_Journeys_JourneyId" FOREIGN KEY ("JourneyId") REFERENCES "Journeys" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_JourneyAssets_People_PersonId" FOREIGN KEY ("PersonId") REFERENCES "People" ("Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_JourneyAssets_Sections_FromSectionId" FOREIGN KEY ("FromSectionId") REFERENCES "Sections" ("Id") ON DELETE SET NULL
);

CREATE TABLE "DatedEvents" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_DatedEvents" PRIMARY KEY AUTOINCREMENT,
    "AgentName" TEXT NULL,
    "AgentReader" TEXT NULL,
    "AgentReaderId" TEXT NULL,
    "ConceptId" INTEGER NOT NULL,
    "Date" TEXT NOT NULL,
    "Model" TEXT NULL,
    "Name" TEXT NOT NULL,
    "Quote" TEXT NULL,
    "WrittenAt" TEXT NOT NULL,
    CONSTRAINT "FK_DatedEvents_Concepts_ConceptId" FOREIGN KEY ("ConceptId") REFERENCES "Concepts" ("Id") ON DELETE CASCADE
);

CREATE UNIQUE INDEX "IX_Sections_ConceptId_Position" ON "Sections" ("ConceptId", "Position");

CREATE UNIQUE INDEX "IX_Sections_EarlierConceptId_Version_Position" ON "Sections" ("EarlierConceptId", "Version", "Position");

CREATE INDEX "IX_Sections_TopicId" ON "Sections" ("TopicId");

CREATE UNIQUE INDEX "IX_Passages_SectionId_Number" ON "Passages" ("SectionId", "Number");

CREATE INDEX "IX_JourneyAssets_FromConceptId" ON "JourneyAssets" ("FromConceptId");

CREATE INDEX "IX_JourneyAssets_FromSectionId" ON "JourneyAssets" ("FromSectionId");

CREATE INDEX "IX_JourneyAssets_JourneyId" ON "JourneyAssets" ("JourneyId");

CREATE INDEX "IX_JourneyAssets_PersonId" ON "JourneyAssets" ("PersonId");

CREATE INDEX "IX_DatedEvents_ConceptId" ON "DatedEvents" ("ConceptId");

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261216012159_CreateJourneys', '11.0.1');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261216032134_BridgesBetweenConcepts', '11.0.1');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261220055255_Version30', '11.0.1');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261220155016_Version31', '11.0.1');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261220204129_Version32', '11.0.1');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261220223828_Version33', '11.0.1');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261220230150_Version34', '11.0.1');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261224224711_Version35', '11.0.1');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261224230321_Version36', '11.0.1');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261225161541_Version37', '11.0.1');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261227200930_Version38', '11.0.1');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261227225708_Version39', '11.0.1');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261227234519_Version40', '11.0.1');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261229015108_Version41', '11.0.1');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261229222823_Version42', '11.0.1');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261230050521_Version43', '11.0.1');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261230191235_Version44', '11.0.1');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261230213804_Version45', '11.0.1');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261230231436_Version46', '11.0.1');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20270101060031_Version47', '11.0.1');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20270102010818_Version48', '11.0.1');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20270102050757_Version49', '11.0.1');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20270102070226_Version50', '11.0.1');
INSERT INTO "People" ("Id", "Name", "Email", "EmailConfirmed", "Role", "CreatedAt", "InvitedById", "RemovedAt", "DefaultSources", "AutomaticDiagramExtraction") VALUES ('019B1A00-0000-7000-8000-000000000001', '', NULL, 0, 'Admin', '2026-12-16 03:47:03.6779661', NULL, NULL, NULL, 0);
INSERT INTO "People" ("Id", "Name", "Email", "EmailConfirmed", "Role", "CreatedAt", "InvitedById", "RemovedAt", "DefaultSources", "AutomaticDiagramExtraction") VALUES ('8D1B9D63-4F3B-4C1E-9A55-1F2F3A4B5C6D', 'Robin', 'robin@example.com', 1, 'Reader', '2026-12-16 03:00:00', '019B1A00-0000-7000-8000-000000000001', NULL, NULL, 1);
INSERT INTO "Journeys" ("Id", "OwnerId", "StartedAt", "UpdatedAt", "Sources", "Goal", "Subject", "Sharing", "SharedAt", "PublicToken", "PublicSince", "ArchivedAt", "LockedById", "LockedAt", "LockedUntil", "Began_Agent", "Began_ExportedAt", "Began_From", "Began_ImportedAt", "Began_KnowsWhereItCameFrom", "Began_Way", "ListedAt", "ListedToken") VALUES ('01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', '019B1A00-0000-7000-8000-000000000001', '2026-12-16 03:47:04.7838441', '2026-12-16 03:47:06.6528361', '[]', 'Understand how lava flows', 'EarthAndSpace', 'Private', NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, 'Name', NULL, NULL, 'Home', NULL, NULL);
INSERT INTO "Journeys" ("Id", "OwnerId", "StartedAt", "UpdatedAt", "Sources", "Goal", "Subject", "Sharing", "SharedAt", "PublicToken", "PublicSince", "ArchivedAt", "LockedById", "LockedAt", "LockedUntil", "Began_Agent", "Began_ExportedAt", "Began_From", "Began_ImportedAt", "Began_KnowsWhereItCameFrom", "Began_Way", "ListedAt", "ListedToken") VALUES ('01A27D10-0000-7000-8000-000000000002', '019B1A00-0000-7000-8000-000000000001', '2026-12-16 04:10:00', '2026-12-16 04:12:00', '[]', NULL, 'EarthAndSpace', 'Private', NULL, 'cHVibGljLWxpbmstb2YtdGhlLWpvdXJuZXktQXNoLTE', '2026-12-16 04:20:00', NULL, NULL, NULL, NULL, NULL, NULL, 'Name', NULL, NULL, 'Home', '2026-12-16 04:30:00', 'bGlzdGVkLWxpbmstb2YtdGhlLWpvdXJuZXktQXNoLTE');
INSERT INTO "Passkeys" ("Id", "PersonId", "CredentialId", "PublicKey", "Name", "CreatedAt", "LastUsedAt", "SignCount", "Transports", "IsUserVerified", "IsBackupEligible", "IsBackedUp", "AttestationObject", "ClientDataJson", "Aaguid") VALUES ('2C7E1A90-5D4B-4E6F-8A1B-0C9D8E7F6A5B', '8D1B9D63-4F3B-4C1E-9A55-1F2F3A4B5C6D', X'01020304', X'05060708', 'Safari on iPhone', '2026-12-16 03:00:00', NULL, 0, '["internal"]', 1, 0, 0, X'09', X'0A', NULL);
INSERT INTO "Sessions" ("Id", "PersonId", "TokenHash", "Device", "CreatedAt", "LastSeenAt", "ExpiresAt", "HowSignedIn") VALUES ('4E5F6A7B-8C9D-4E0F-9A1B-2C3D4E5F6A7B', '8D1B9D63-4F3B-4C1E-9A55-1F2F3A4B5C6D', 'c2Vzc2lvbi10b2tlbi1oYXNo', 'Safari on iPhone', '2026-12-16 03:00:00', '2026-12-16 03:00:00', '2027-01-15 03:00:00', 'Setup');
INSERT INTO "Concepts" ("Id", "Name", "NameKey", "Why", "ParentId", "Origin", "Side", "Tone", "Summary", "OtherNames", "Reader", "ReaderId", "AnchorSourceId", "AnchorKey", "BridgeId", "HopLabel", "LooseTopicId", "SuggestedAt", "ExploredAt", "OpenedAt", "JourneyId", "MergedNames", "WikipediaLinked", "HopEvidence") VALUES (1, 'Lava', 'lava', '', NULL, 'Start', 1, 0, 'A scripted summary of Lava.', '["Lavaite"]', NULL, '019B1A00-0000-7000-8000-000000000001', NULL, NULL, NULL, NULL, NULL, '2026-12-16 03:47:04.7838441', '2026-12-16 03:47:05.9819933', NULL, '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', '[]', NULL, NULL);
INSERT INTO "Concepts" ("Id", "Name", "NameKey", "Why", "ParentId", "Origin", "Side", "Tone", "Summary", "OtherNames", "Reader", "ReaderId", "AnchorSourceId", "AnchorKey", "BridgeId", "HopLabel", "LooseTopicId", "SuggestedAt", "ExploredAt", "OpenedAt", "JourneyId", "MergedNames", "WikipediaLinked", "HopEvidence") VALUES (2, 'Obsidian', 'obsidian', 'From the scripted model''s list', 1, 'Suggested', 1, 1, '', '[]', NULL, NULL, NULL, NULL, NULL, NULL, NULL, '2026-12-16 03:47:06.1500936', NULL, NULL, '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', '[]', NULL, NULL);
INSERT INTO "Concepts" ("Id", "Name", "NameKey", "Why", "ParentId", "Origin", "Side", "Tone", "Summary", "OtherNames", "Reader", "ReaderId", "AnchorSourceId", "AnchorKey", "BridgeId", "HopLabel", "LooseTopicId", "SuggestedAt", "ExploredAt", "OpenedAt", "JourneyId", "MergedNames", "WikipediaLinked", "HopEvidence") VALUES (3, 'Pumice', 'pumice', 'From the scripted model''s list', 1, 'Suggested', -1, 2, 'A scripted summary of Pumice.', '["Pumice stone"]', NULL, NULL, NULL, NULL, NULL, NULL, NULL, '2026-12-16 03:47:06.1500936', '2026-12-16 03:48:30', NULL, '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', '["Pumice stone"]', NULL, NULL);
INSERT INTO "Concepts" ("Id", "Name", "NameKey", "Why", "ParentId", "Origin", "Side", "Tone", "Summary", "OtherNames", "Reader", "ReaderId", "AnchorSourceId", "AnchorKey", "BridgeId", "HopLabel", "LooseTopicId", "SuggestedAt", "ExploredAt", "OpenedAt", "JourneyId", "MergedNames", "WikipediaLinked", "HopEvidence") VALUES (4, 'Tephra', 'tephra', 'From the scripted model''s list', 1, 'Suggested', 1, 3, '', '[]', NULL, NULL, NULL, NULL, NULL, NULL, NULL, '2026-12-16 03:47:06.1500936', NULL, NULL, '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', '[]', NULL, NULL);
INSERT INTO "Concepts" ("Id", "Name", "NameKey", "Why", "ParentId", "Origin", "Side", "Tone", "Summary", "OtherNames", "Reader", "ReaderId", "AnchorSourceId", "AnchorKey", "BridgeId", "HopLabel", "LooseTopicId", "SuggestedAt", "ExploredAt", "OpenedAt", "JourneyId", "MergedNames", "WikipediaLinked", "HopEvidence") VALUES (5, 'Scoria', 'scoria', 'From the scripted model''s list', 1, 'Suggested', -1, 4, '', '[]', NULL, NULL, NULL, NULL, NULL, NULL, NULL, '2026-12-16 03:47:06.1500936', NULL, NULL, '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', '[]', NULL, NULL);
INSERT INTO "Concepts" ("Id", "Name", "NameKey", "Why", "ParentId", "Origin", "Side", "Tone", "Summary", "OtherNames", "Reader", "ReaderId", "AnchorSourceId", "AnchorKey", "BridgeId", "HopLabel", "LooseTopicId", "SuggestedAt", "ExploredAt", "OpenedAt", "JourneyId", "MergedNames", "WikipediaLinked", "HopEvidence") VALUES (6, 'the scripted model', 'the scripted model', 'You highlighted it', 1, 'Highlight', 1, 5, '', '[]', NULL, '019B1A00-0000-7000-8000-000000000001', NULL, NULL, NULL, NULL, NULL, '2026-12-16 03:47:06.6528361', NULL, NULL, '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', '[]', NULL, NULL);
INSERT INTO "Concepts" ("Id", "Name", "NameKey", "Why", "ParentId", "Origin", "Side", "Tone", "Summary", "OtherNames", "Reader", "ReaderId", "AnchorSourceId", "AnchorKey", "BridgeId", "HopLabel", "LooseTopicId", "SuggestedAt", "ExploredAt", "OpenedAt", "JourneyId", "MergedNames", "WikipediaLinked", "HopEvidence") VALUES (7, 'Basalt', 'basalt', '', 1, 'Bridge', 1, 1, '', '[]', NULL, NULL, NULL, NULL, '5A1D0E2B-0000-4000-8000-000000000001', 'Lava cools into', NULL, '2026-12-16 03:48:00', NULL, NULL, '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', '[]', 1, NULL);
INSERT INTO "Concepts" ("Id", "Name", "NameKey", "Why", "ParentId", "Origin", "Side", "Tone", "Summary", "OtherNames", "Reader", "ReaderId", "AnchorSourceId", "AnchorKey", "BridgeId", "HopLabel", "LooseTopicId", "SuggestedAt", "ExploredAt", "OpenedAt", "JourneyId", "MergedNames", "WikipediaLinked", "HopEvidence") VALUES (8, 'Giant''s Causeway', 'giant''s causeway', '', 7, 'Loose', 1, 1, '', '[]', NULL, NULL, NULL, NULL, '5A1D0E2B-0000-4000-8000-000000000001', 'Basalt cools into columns of', '7C3E9F40-0000-4000-8000-000000000001', '2026-12-16 03:48:00', NULL, NULL, '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', '[]', NULL, NULL);
INSERT INTO "Concepts" ("Id", "Name", "NameKey", "Why", "ParentId", "Origin", "Side", "Tone", "Summary", "OtherNames", "Reader", "ReaderId", "AnchorSourceId", "AnchorKey", "BridgeId", "HopLabel", "LooseTopicId", "SuggestedAt", "ExploredAt", "OpenedAt", "JourneyId", "MergedNames", "WikipediaLinked", "HopEvidence") VALUES (9, 'Volcanic glass', 'volcanic glass', '', 1, 'Bridge', -1, 2, '', '[]', NULL, NULL, NULL, NULL, '5A1D0E2B-0000-4000-8000-000000000002', 'Lava quenched fast becomes', NULL, '2026-12-16 03:49:00', NULL, NULL, '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', '[]', NULL, NULL);
INSERT INTO "Concepts" ("Id", "Name", "NameKey", "Why", "ParentId", "Origin", "Side", "Tone", "Summary", "OtherNames", "Reader", "ReaderId", "AnchorSourceId", "AnchorKey", "BridgeId", "HopLabel", "LooseTopicId", "SuggestedAt", "ExploredAt", "OpenedAt", "JourneyId", "MergedNames", "WikipediaLinked", "HopEvidence") VALUES (10, 'Ash', 'ash', '', NULL, 'Start', 1, 0, 'A scripted summary of Ash.', '[]', NULL, '019B1A00-0000-7000-8000-000000000001', NULL, NULL, NULL, NULL, NULL, '2026-12-16 04:10:00', '2026-12-16 04:12:00', NULL, '01A27D10-0000-7000-8000-000000000002', '[]', NULL, NULL);
INSERT INTO "Concepts" ("Id", "Name", "NameKey", "Why", "ParentId", "Origin", "Side", "Tone", "Summary", "OtherNames", "Reader", "ReaderId", "AnchorSourceId", "AnchorKey", "BridgeId", "HopLabel", "LooseTopicId", "SuggestedAt", "ExploredAt", "OpenedAt", "JourneyId", "MergedNames", "WikipediaLinked", "HopEvidence") VALUES (11, 'Blade Runner', 'blade runner', 'Ash hangs over its city', 10, 'Suggested', 1, 1, '', '[]', NULL, NULL, 'films-tv', 'wikidata:Q184843', NULL, NULL, NULL, '2026-12-16 04:12:00', NULL, NULL, '01A27D10-0000-7000-8000-000000000002', '[]', NULL, NULL);
INSERT INTO "CrossLinks" ("Id", "FromId", "ToId", "Label", "CreatedAt", "JourneyId") VALUES (1, 9, 3, 'cools into', '2026-12-16 03:49:00', '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0');
INSERT INTO "ModelCalls" ("Id", "At", "Provider", "Model", "Kind", "JourneyId", "ConceptId", "PersonId", "AgentTokenId", "InputTokens", "CachedInputTokens", "OutputTokens", "ReasoningTokens", "Cost") VALUES (1, '2026-12-16 03:47:05.9199844', 'Scripted', 'scripted', 'Explore', '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', 1, '019B1A00-0000-7000-8000-000000000001', NULL, 281, 0, 65, 0, NULL);
INSERT INTO "ModelCalls" ("Id", "At", "Provider", "Model", "Kind", "JourneyId", "ConceptId", "PersonId", "AgentTokenId", "InputTokens", "CachedInputTokens", "OutputTokens", "ReasoningTokens", "Cost") VALUES (2, '2026-12-16 03:47:06.1071812', 'Scripted', 'scripted', 'Explore', '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', 1, '019B1A00-0000-7000-8000-000000000001', NULL, 503, 0, 286, 0, NULL);
INSERT INTO "ModelCalls" ("Id", "At", "Provider", "Model", "Kind", "JourneyId", "ConceptId", "PersonId", "AgentTokenId", "InputTokens", "CachedInputTokens", "OutputTokens", "ReasoningTokens", "Cost") VALUES (3, '2026-12-16 03:47:06.5714852', 'Scripted', 'scripted', 'Chat', '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', 1, '019B1A00-0000-7000-8000-000000000001', NULL, 411, 0, 18, 0, NULL);
INSERT INTO "ModelCalls" ("Id", "At", "Provider", "Model", "Kind", "JourneyId", "ConceptId", "PersonId", "AgentTokenId", "InputTokens", "CachedInputTokens", "OutputTokens", "ReasoningTokens", "Cost") VALUES (4, '2026-12-16 03:47:06.6435903', 'Scripted', 'scripted', 'Highlight', '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', 1, '019B1A00-0000-7000-8000-000000000001', NULL, 411, 0, 14, 0, NULL);
INSERT INTO "ChatEntries" ("Id", "Speaker", "Text", "At", "Model", "Provider", "Cited", "ChatId", "LeftOut", "Suggested") VALUES (1, 'Reader', 'Why does it glow?', '2026-12-16 03:47:06.3914262', NULL, NULL, NULL, 1, 0, NULL);
INSERT INTO "ChatEntries" ("Id", "Speaker", "Text", "At", "Model", "Provider", "Cited", "ChatId", "LeftOut", "Suggested") VALUES (2, 'Model', 'The scripted model chats about Lava with this reply, whatever was said.', '2026-12-16 03:47:06.4895261', 'scripted', 'Scripted', NULL, 1, 0, NULL);
INSERT INTO "ChatEntries" ("Id", "Speaker", "Text", "At", "Model", "Provider", "Cited", "ChatId", "LeftOut", "Suggested") VALUES (3, 'Reader', 'What would you suggest?', '2026-12-27 20:15:00', NULL, NULL, NULL, 2, 0, NULL);
INSERT INTO "ChatEntries" ("Id", "Speaker", "Text", "At", "Model", "Provider", "Cited", "ChatId", "LeftOut", "Suggested") VALUES (4, 'Model', 'The scripted model chats about the whole journey, from Lava on, whatever was said.', '2026-12-27 20:15:01', 'scripted', 'Scripted', NULL, 2, 3, '[{"name":"Magma chamber","why":"Where it all begins","underId":1,"under":"Lava"}]');
INSERT INTO "Highlights" ("Id", "Words", "Start", "CreatedAt", "TopicId", "PersonId", "SectionId") VALUES (1, 'the scripted model', 0, '2026-12-16 03:47:06.6528361', 6, '019B1A00-0000-7000-8000-000000000001', 1);
INSERT INTO "ConceptSearch" (rowid, "Name", "OtherNames", "Summary", "Body") VALUES (1, 'Lava', 'Lavaite', 'A scripted summary of Lava.', 'Lava is explained here by the scripted model, which writes the same few sentences for every Concept so
that the app can be tried without an AI provider.

Nothing in this text is true. The Related Topics below come from a fixed list of words about volcanoes.');
INSERT INTO "ConceptSearch" (rowid, "Name", "OtherNames", "Summary", "Body") VALUES (3, 'Pumice', '', 'A scripted summary of Pumice.', 'Pumice is explained here by the scripted model, which writes the same few sentences for every Concept so that the app can be tried without an AI provider.');
INSERT INTO "Bridges" ("Id", "CreatedAt", "FromId", "JourneyId", "PersonId", "Reach", "Reader", "ToId", "Why", "ClosingWikipediaLinked", "ClosingEvidence") VALUES ('5A1D0E2B-0000-4000-8000-000000000001', '2026-12-16 03:48:00', 1, '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', '019B1A00-0000-7000-8000-000000000001', 'Middling', NULL, NULL, NULL, NULL, NULL);
INSERT INTO "Bridges" ("Id", "CreatedAt", "FromId", "JourneyId", "PersonId", "Reach", "Reader", "ToId", "Why", "ClosingWikipediaLinked", "ClosingEvidence") VALUES ('5A1D0E2B-0000-4000-8000-000000000002', '2026-12-16 03:49:00', 1, '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', '019B1A00-0000-7000-8000-000000000001', 'Middling', NULL, 3, 'By way of volcanic glass', 0, NULL);
INSERT INTO "Associations" ("Id", "AssetId", "ConceptId", "CreatedAt") VALUES (1, '3E7A0C11-0000-7000-8000-000000000001', 1, '2026-12-20 06:00:00');
INSERT INTO "Associations" ("Id", "AssetId", "ConceptId", "CreatedAt") VALUES (2, '3E7A0C11-0000-7000-8000-000000000001', 3, '2026-12-20 06:00:00');
INSERT INTO "Associations" ("Id", "AssetId", "ConceptId", "CreatedAt") VALUES (3, '3E7A0C11-0000-7000-8000-000000000002', 3, '2026-12-20 16:00:00');
INSERT INTO "Associations" ("Id", "AssetId", "ConceptId", "CreatedAt") VALUES (4, '3E7A0C11-0000-7000-8000-000000000004', 1, '2026-12-24 22:00:00');
INSERT INTO "Associations" ("Id", "AssetId", "ConceptId", "CreatedAt") VALUES (5, '3E7A0C11-0000-7000-8000-000000000005', 1, '2026-12-27 21:00:00');
INSERT INTO "LinkedPages" ("Id", "Url", "Title", "PersonId", "Reader", "AddedAt", "ConceptId") VALUES (1, 'https://example.com/lava', 'Lava in the news', '019B1A00-0000-7000-8000-000000000001', NULL, '2026-12-24 23:00:00', 1);
INSERT INTO "Chats" ("Id", "ConceptId", "DrawOnSources", "JourneyId", "PersonId") VALUES (1, 1, 0, '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', '019B1A00-0000-7000-8000-000000000001');
INSERT INTO "Chats" ("Id", "ConceptId", "DrawOnSources", "JourneyId", "PersonId") VALUES (2, NULL, 1, '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', '019B1A00-0000-7000-8000-000000000001');
INSERT INTO "LooseTopics" ("Id", "CreatedAt", "FromReplyId", "JourneyId", "Name", "NameKey", "PersonId", "Reader", "Why") VALUES ('7C3E9F40-0000-4000-8000-000000000001', '2026-12-16 03:48:00', NULL, '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', 'Giant''s Causeway', 'giant''s causeway', '019B1A00-0000-7000-8000-000000000001', NULL, NULL);
INSERT INTO "LooseTopics" ("Id", "CreatedAt", "FromReplyId", "JourneyId", "Name", "NameKey", "PersonId", "Reader", "Why") VALUES ('7C3E9F40-0000-4000-8000-000000000002', '2026-12-27 20:16:00', 4, '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', 'Hot spot', 'hot spot', '019B1A00-0000-7000-8000-000000000001', NULL, NULL);
INSERT INTO "JourneyPlans" ("JourneyId", "State", "FinishedAt") VALUES ('01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', '{"approach":"Overview","grouping":"By question","reference":"","inventory":["Pumice"],"stones":[{"id":1,"name":"Lava"},{"id":3,"name":"Pumice"}],"maxConcepts":30,"maxDepth":3,"maxWidth":6,"maxCrossLinks":15,"detailed":false,"stopAt":0.5,"failures":[],"links":[],"proposals":[],"linkedAt":null}', NULL);
INSERT INTO "Eras" ("Id", "Name", "Date", "ConceptId", "AgentName", "AgentReaderId", "AgentReader", "Model", "WrittenAt", "JourneyId") VALUES (1, 'Antiquity', '-07XX/0476', 1, 'Claude Code', '019B1A00-0000-7000-8000-000000000001', NULL, 'claude-opus', '2026-12-29 22:00:00', '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0');
INSERT INTO "Eras" ("Id", "Name", "Date", "ConceptId", "AgentName", "AgentReaderId", "AgentReader", "Model", "WrittenAt", "JourneyId") VALUES (2, 'Today', '1945/..', NULL, NULL, NULL, NULL, NULL, '2026-12-29 22:00:00', '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0');
INSERT INTO "RuntimeSettings" ("Id", "BridgeChecks", "ChangedBy", "ChangedAt") VALUES (1, 'AdminsOnly', '019B1A00-0000-7000-8000-000000000001', '2026-12-30 20:00:00');
INSERT INTO "Asks" ("Id", "Seq", "PersonId", "Kind", "JourneyId", "ConceptIds", "State", "AskedAt", "WaitingSince", "TokenId", "By", "Note", "Done", "Of", "HeardAt", "EndedAt", "Documents", "Words", "WrittenAt", "SectionId", "Start", "TopicId", "BridgeId", "LooseTopicId", "Reach", "ReplacingId") VALUES ('019B7000-0000-7000-8000-000000000001', 1798668000000, '019B1A00-0000-7000-8000-000000000001', 'explore', '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', '[3]', 'Done', '2026-12-30 22:00:00', '2026-12-30 22:00:00', NULL, 'Claude Code', NULL, 2, 2, '2026-12-30 22:04:00', '2026-12-30 22:05:00', NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL);
INSERT INTO "Asks" ("Id", "Seq", "PersonId", "Kind", "JourneyId", "ConceptIds", "State", "AskedAt", "WaitingSince", "TokenId", "By", "Note", "Done", "Of", "HeardAt", "EndedAt", "Documents", "Words", "WrittenAt", "SectionId", "Start", "TopicId", "BridgeId", "LooseTopicId", "Reach", "ReplacingId") VALUES ('019B7000-0000-7000-8000-000000000003', 1798668800000, '019B1A00-0000-7000-8000-000000000001', 'question', '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', '[3]', 'Done', '2026-12-30 22:00:00', '2026-12-30 22:00:00', NULL, 'Claude Code', NULL, 2, 2, '2026-12-30 22:04:00', '2026-12-30 22:05:00', '[]', 'How did it form?', '2026-12-30 22:04:00', NULL, NULL, NULL, NULL, NULL, NULL, NULL);
INSERT INTO "Asks" ("Id", "Seq", "PersonId", "Kind", "JourneyId", "ConceptIds", "State", "AskedAt", "WaitingSince", "TokenId", "By", "Note", "Done", "Of", "HeardAt", "EndedAt", "Documents", "Words", "WrittenAt", "SectionId", "Start", "TopicId", "BridgeId", "LooseTopicId", "Reach", "ReplacingId") VALUES ('019B7000-0000-7000-8000-000000000002', 1798668600000, '019B1A00-0000-7000-8000-000000000001', 'explore', '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', '[4]', 'Waiting', '2026-12-30 22:10:00', '2026-12-30 22:10:00', NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL);
INSERT INTO "Asks" ("Id", "Seq", "PersonId", "Kind", "JourneyId", "ConceptIds", "State", "AskedAt", "WaitingSince", "TokenId", "By", "Note", "Done", "Of", "HeardAt", "EndedAt", "Documents", "Words", "WrittenAt", "SectionId", "Start", "TopicId", "BridgeId", "LooseTopicId", "Reach", "ReplacingId") VALUES ('019B7000-0000-7000-8000-000000000004', 1798668900000, '019B1A00-0000-7000-8000-000000000001', 'highlight', '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', '[3]', 'Done', '2026-12-30 22:00:00', '2026-12-30 22:00:00', NULL, 'Claude Code', NULL, 2, 2, '2026-12-30 22:04:00', '2026-12-30 22:05:00', NULL, 'the scripted model', '2026-12-30 22:04:00', 1, 0, 6, NULL, NULL, NULL, NULL);
INSERT INTO "Asks" ("Id", "Seq", "PersonId", "Kind", "JourneyId", "ConceptIds", "State", "AskedAt", "WaitingSince", "TokenId", "By", "Note", "Done", "Of", "HeardAt", "EndedAt", "Documents", "Words", "WrittenAt", "SectionId", "Start", "TopicId", "BridgeId", "LooseTopicId", "Reach", "ReplacingId") VALUES ('019B7000-0000-7000-8000-000000000005', 1798668900000, '019B1A00-0000-7000-8000-000000000001', 'bridge', '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', '[3]', 'Declined', '2026-12-30 22:00:00', '2026-12-30 22:00:00', NULL, 'Claude Code', 'Nothing leads there.', NULL, NULL, '2026-12-30 22:04:00', '2026-12-30 22:05:00', NULL, NULL, NULL, NULL, NULL, NULL, '019B7000-0000-7000-8000-0000000000A3', '019B7000-0000-7000-8000-0000000000A1', 'Close', '019B7000-0000-7000-8000-0000000000A2');
INSERT INTO "Sections" ("Id", "AgentName", "AgentReader", "AgentReaderId", "Asset_Author", "Asset_Height", "Asset_Key", "Asset_Kind", "Asset_Licence", "Asset_MediaType", "Asset_SourceId", "Asset_Title", "Asset_Url", "Asset_Width", "CarriedFromId", "ConceptId", "EarlierConceptId", "Model", "Position", "Provider", "Text", "TopicId", "Version", "WrittenAt") VALUES (1, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, 1, NULL, 'scripted', 0, 'Scripted', 'Lava is explained here by the scripted model, which writes the same few sentences for every Concept so
that the app can be tried without an AI provider.

Nothing in this text is true. The Related Topics below come from a fixed list of words about volcanoes.', NULL, 1, '2026-12-16 03:47:05.9819933');
INSERT INTO "Sections" ("Id", "AgentName", "AgentReader", "AgentReaderId", "Asset_Author", "Asset_Height", "Asset_Key", "Asset_Kind", "Asset_Licence", "Asset_MediaType", "Asset_SourceId", "Asset_Title", "Asset_Url", "Asset_Width", "CarriedFromId", "ConceptId", "EarlierConceptId", "Model", "Position", "Provider", "Text", "TopicId", "Version", "WrittenAt") VALUES (2, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, 3, 'scripted', 0, 'Scripted', 'Pumice is explained here by the scripted model, which writes the same few sentences for every Concept so that the app can be tried without an AI provider.', NULL, 1, '2026-12-16 03:48:30');
INSERT INTO "Sections" ("Id", "AgentName", "AgentReader", "AgentReaderId", "Asset_Author", "Asset_Height", "Asset_Key", "Asset_Kind", "Asset_Licence", "Asset_MediaType", "Asset_SourceId", "Asset_Title", "Asset_Url", "Asset_Width", "CarriedFromId", "ConceptId", "EarlierConceptId", "Model", "Position", "Provider", "Text", "TopicId", "Version", "WrittenAt") VALUES (3, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, 2, 3, NULL, 'scripted', 0, 'Scripted', 'Pumice is explained here by the scripted model, which writes the same few sentences for every Concept so that the app can be tried without an AI provider.', NULL, 2, '2026-12-16 03:48:30');
INSERT INTO "JourneyAssets" ("Id", "AddedAt", "AgentName", "FromAgent", "FromAt", "FromConceptId", "FromConceptName", "FromModel", "FromProvider", "FromSectionId", "FromVersion", "FromWrittenAt", "Height", "JourneyId", "Kind", "MapGooglePlaceId", "MapLatitude", "MapLongitude", "MapPlace", "MapZoom", "MediaType", "Origin", "PersonId", "Reader", "Sha256", "Size", "Text", "Title", "Width") VALUES ('3E7A0C11-0000-7000-8000-000000000005', '2026-12-27 21:00:00', NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, 0, '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', 'Map', NULL, 37.7510042, 14.9934349, 'Mount Etna, Sicily', 12, 'application/vnd.lapillos.map+json', 'Upload', '019B1A00-0000-7000-8000-000000000001', NULL, 'c6c27247833c107b1f59486be010bb32674d3307b8ed4d8e8f76b842df0e1925', 85, NULL, 'Mount Etna', 0);
INSERT INTO "JourneyAssets" ("Id", "AddedAt", "AgentName", "FromAgent", "FromAt", "FromConceptId", "FromConceptName", "FromModel", "FromProvider", "FromSectionId", "FromVersion", "FromWrittenAt", "Height", "JourneyId", "Kind", "MapGooglePlaceId", "MapLatitude", "MapLongitude", "MapPlace", "MapZoom", "MediaType", "Origin", "PersonId", "Reader", "Sha256", "Size", "Text", "Title", "Width") VALUES ('3E7A0C11-0000-7000-8000-000000000004', '2026-12-24 22:00:00', NULL, NULL, 47, 1, 'Lava', 'scripted', 'Scripted', NULL, 1, '2026-12-16 03:47:06.4895261', 0, '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', 'Diagram', NULL, NULL, NULL, NULL, NULL, 'text/vnd.mermaid', 'Chat', '019B1A00-0000-7000-8000-000000000001', NULL, '83ecdcd6c5bc3ed783dbe960d2ddae7866938572cedf4f6e486dbb71e1f9acfb', 46, 'flowchart LR
A[Magma rises] --> B[Gas escapes]', 'Flowchart from Lava', 0);
INSERT INTO "JourneyAssets" ("Id", "AddedAt", "AgentName", "FromAgent", "FromAt", "FromConceptId", "FromConceptName", "FromModel", "FromProvider", "FromSectionId", "FromVersion", "FromWrittenAt", "Height", "JourneyId", "Kind", "MapGooglePlaceId", "MapLatitude", "MapLongitude", "MapPlace", "MapZoom", "MediaType", "Origin", "PersonId", "Reader", "Sha256", "Size", "Text", "Title", "Width") VALUES ('3E7A0C11-0000-7000-8000-000000000001', '2026-12-20 06:00:00', NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, 1, '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', 'Image', NULL, NULL, NULL, NULL, NULL, 'image/png', 'Upload', '019B1A00-0000-7000-8000-000000000001', NULL, 'f4e8c2a1b9d7e6c5a4f3b2e1d0c9b8a7f6e5d4c3b2a1f0e9d8c7b6a5f4e3d2c1', 67, NULL, 'Lava flow at night', 1);
INSERT INTO "JourneyAssets" ("Id", "AddedAt", "AgentName", "FromAgent", "FromAt", "FromConceptId", "FromConceptName", "FromModel", "FromProvider", "FromSectionId", "FromVersion", "FromWrittenAt", "Height", "JourneyId", "Kind", "MapGooglePlaceId", "MapLatitude", "MapLongitude", "MapPlace", "MapZoom", "MediaType", "Origin", "PersonId", "Reader", "Sha256", "Size", "Text", "Title", "Width") VALUES ('3E7A0C11-0000-7000-8000-000000000003', '2026-12-20 22:00:00', NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, 0, '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', 'Document', NULL, NULL, NULL, NULL, NULL, 'application/pdf', 'Upload', '019B1A00-0000-7000-8000-000000000001', NULL, '0f1e2d3c4b5a69788796a5b4c3d2e1f00f1e2d3c4b5a69788796a5b4c3d2e1f0', 1024, NULL, 'Field notes on lava', 0);
INSERT INTO "JourneyAssets" ("Id", "AddedAt", "AgentName", "FromAgent", "FromAt", "FromConceptId", "FromConceptName", "FromModel", "FromProvider", "FromSectionId", "FromVersion", "FromWrittenAt", "Height", "JourneyId", "Kind", "MapGooglePlaceId", "MapLatitude", "MapLongitude", "MapPlace", "MapZoom", "MediaType", "Origin", "PersonId", "Reader", "Sha256", "Size", "Text", "Title", "Width") VALUES ('3E7A0C11-0000-7000-8000-000000000002', '2026-12-20 16:00:00', NULL, NULL, 0, 3, 'Pumice', 'scripted', 'Scripted', 2, 1, '2026-12-16 03:48:30', 0, '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', 'Diagram', NULL, NULL, NULL, NULL, NULL, 'text/vnd.mermaid', 'Extraction', '019B1A00-0000-7000-8000-000000000001', NULL, '91f5d04b5cb6e5b04d9a8da4a96b29f3e3d31090fda60f82b996c818deba4013', 34, 'flowchart LR
A[Lava] --> B[Pumice]', 'Flowchart from Pumice', 0);
INSERT INTO "DatedEvents" ("Id", "AgentName", "AgentReader", "AgentReaderId", "ConceptId", "Date", "Model", "Name", "Quote", "WrittenAt") VALUES (1, 'Claude Code', NULL, '019B1A00-0000-7000-8000-000000000001', 1, '0079-08-24?', 'claude-opus', 'Pompeii is buried', 'the scripted model', '2026-12-29 22:00:00');
INSERT INTO "DatedEvents" ("Id", "AgentName", "AgentReader", "AgentReaderId", "ConceptId", "Date", "Model", "Name", "Quote", "WrittenAt") VALUES (2, 'Claude Code', 'Ada', NULL, 3, '2026-05', NULL, 'A visit to Etna', NULL, '2026-12-29 22:00:00');
