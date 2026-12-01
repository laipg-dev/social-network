START TRANSACTION;

DROP INDEX "IX_RealtimeOutboxMessages_DispatchedAtUtc_NextAttemptAtUtc_Cre~";

ALTER TABLE "RealtimeOutboxMessages" ADD "ProcessingUntilUtc" timestamp with time zone;

CREATE INDEX "IX_RealtimeOutboxMessages_DispatchedAtUtc_ProcessingUntilUtc_N~" ON "RealtimeOutboxMessages" ("DispatchedAtUtc", "ProcessingUntilUtc", "NextAttemptAtUtc", "CreatedAtUtc");

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261121110001_M4RealtimeOutboxLease', '8.0.34');

COMMIT;

START TRANSACTION;

ALTER TABLE "PostReactions" ADD "QuarantinedAt" timestamp with time zone;

ALTER TABLE "CommentReactions" ADD "QuarantinedAt" timestamp with time zone;

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261127180850_M4ReactionQuarantine', '8.0.34');

COMMIT;

START TRANSACTION;

ALTER TABLE "Conversations" ADD "DirectPairKey" character varying(73);

ALTER TABLE "Conversations" ADD "LastMessageAt" timestamp with time zone;

ALTER TABLE "ConversationMembers" ADD "LastReadAt" timestamp with time zone;

CREATE UNIQUE INDEX "IX_Conversations_DirectPairKey" ON "Conversations" ("DirectPairKey");

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261129180323_M5DirectMessaging', '8.0.34');

COMMIT;

START TRANSACTION;

ALTER TABLE "ConversationMembers" ADD "Role" character varying(20) NOT NULL DEFAULT 'MEMBER';

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261129185111_P12GroupConversations', '8.0.34');

COMMIT;

