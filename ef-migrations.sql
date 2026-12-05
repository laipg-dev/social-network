CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "Conversations" (
        "Id" uuid NOT NULL,
        "Type" character varying(20) NOT NULL,
        "Name" character varying(100),
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_Conversations" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "Permissions" (
        "Id" uuid NOT NULL,
        "Code" character varying(100) NOT NULL,
        "Description" character varying(500),
        CONSTRAINT "PK_Permissions" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "Users" (
        "Id" uuid NOT NULL,
        "Email" character varying(255) NOT NULL,
        "Username" character varying(100) NOT NULL,
        "PasswordHash" text NOT NULL,
        "IsActive" boolean NOT NULL,
        "IsEmailVerified" boolean NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_Users" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "Communities" (
        "Id" uuid NOT NULL,
        "OwnerId" uuid NOT NULL,
        "Name" character varying(150) NOT NULL,
        "Slug" character varying(200) NOT NULL,
        "Description" character varying(2000),
        "AvatarUrl" text,
        "CoverUrl" text,
        "IsPublic" boolean NOT NULL,
        "Status" character varying(20) NOT NULL DEFAULT 'ACTIVE',
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_Communities" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_Communities_Users_OwnerId" FOREIGN KEY ("OwnerId") REFERENCES "Users" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "ConversationMembers" (
        "ConversationId" uuid NOT NULL,
        "UserId" uuid NOT NULL,
        "JoinedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_ConversationMembers" PRIMARY KEY ("ConversationId", "UserId"),
        CONSTRAINT "FK_ConversationMembers_Conversations_ConversationId" FOREIGN KEY ("ConversationId") REFERENCES "Conversations" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_ConversationMembers_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "DirectMessages" (
        "Id" uuid NOT NULL,
        "ConversationId" uuid NOT NULL,
        "SenderId" uuid NOT NULL,
        "ReplyToMessageId" uuid,
        "Content" character varying(5000),
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        "DeletedAt" timestamp with time zone,
        CONSTRAINT "PK_DirectMessages" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_DirectMessages_Conversations_ConversationId" FOREIGN KEY ("ConversationId") REFERENCES "Conversations" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_DirectMessages_DirectMessages_ReplyToMessageId" FOREIGN KEY ("ReplyToMessageId") REFERENCES "DirectMessages" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_DirectMessages_Users_SenderId" FOREIGN KEY ("SenderId") REFERENCES "Users" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "EmailVerifications" (
        "Id" uuid NOT NULL,
        "UserId" uuid NOT NULL,
        "TokenHash" text NOT NULL,
        "ExpiresAt" timestamp with time zone NOT NULL,
        "VerifiedAt" timestamp with time zone,
        "CreatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_EmailVerifications" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_EmailVerifications_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "Follows" (
        "FollowerId" uuid NOT NULL,
        "FollowingId" uuid NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_Follows" PRIMARY KEY ("FollowerId", "FollowingId"),
        CONSTRAINT "FK_Follows_Users_FollowerId" FOREIGN KEY ("FollowerId") REFERENCES "Users" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_Follows_Users_FollowingId" FOREIGN KEY ("FollowingId") REFERENCES "Users" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "FriendRequests" (
        "Id" uuid NOT NULL,
        "SenderId" uuid NOT NULL,
        "ReceiverId" uuid NOT NULL,
        "Status" character varying(20) NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "RespondedAt" timestamp with time zone,
        CONSTRAINT "PK_FriendRequests" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_FriendRequests_Users_ReceiverId" FOREIGN KEY ("ReceiverId") REFERENCES "Users" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_FriendRequests_Users_SenderId" FOREIGN KEY ("SenderId") REFERENCES "Users" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "Notifications" (
        "Id" uuid NOT NULL,
        "UserId" uuid NOT NULL,
        "ActorId" uuid,
        "Type" character varying(50) NOT NULL,
        "Title" character varying(200),
        "Content" character varying(1000),
        "ReferenceId" uuid,
        "ReferenceType" character varying(50),
        "IsRead" boolean NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "ReadAt" timestamp with time zone,
        CONSTRAINT "PK_Notifications" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_Notifications_Users_ActorId" FOREIGN KEY ("ActorId") REFERENCES "Users" ("Id") ON DELETE SET NULL,
        CONSTRAINT "FK_Notifications_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "PasswordResets" (
        "Id" uuid NOT NULL,
        "UserId" uuid NOT NULL,
        "TokenHash" text NOT NULL,
        "ExpiresAt" timestamp with time zone NOT NULL,
        "UsedAt" timestamp with time zone,
        "CreatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_PasswordResets" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_PasswordResets_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "RefreshTokens" (
        "Id" uuid NOT NULL,
        "UserId" uuid NOT NULL,
        "Token" text NOT NULL,
        "ExpiresAt" timestamp with time zone NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "RevokedAt" timestamp with time zone,
        "IpAddress" character varying(64),
        "UserAgent" character varying(512),
        CONSTRAINT "PK_RefreshTokens" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_RefreshTokens_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "Reports" (
        "Id" uuid NOT NULL,
        "ReporterId" uuid NOT NULL,
        "TargetType" character varying(50) NOT NULL,
        "TargetId" uuid NOT NULL,
        "Reason" character varying(100) NOT NULL,
        "Description" character varying(2000),
        "Status" character varying(20) NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "ResolvedAt" timestamp with time zone,
        CONSTRAINT "PK_Reports" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_Reports_Users_ReporterId" FOREIGN KEY ("ReporterId") REFERENCES "Users" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "UserBlocks" (
        "BlockerId" uuid NOT NULL,
        "BlockedId" uuid NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_UserBlocks" PRIMARY KEY ("BlockerId", "BlockedId"),
        CONSTRAINT "FK_UserBlocks_Users_BlockedId" FOREIGN KEY ("BlockedId") REFERENCES "Users" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_UserBlocks_Users_BlockerId" FOREIGN KEY ("BlockerId") REFERENCES "Users" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "UserProfiles" (
        "UserId" uuid NOT NULL,
        "DisplayName" character varying(100),
        "Bio" character varying(1000),
        "AvatarUrl" text,
        "CoverUrl" text,
        "DateOfBirth" timestamp with time zone,
        CONSTRAINT "PK_UserProfiles" PRIMARY KEY ("UserId"),
        CONSTRAINT "FK_UserProfiles_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "CommunityBans" (
        "Id" uuid NOT NULL,
        "CommunityId" uuid NOT NULL,
        "UserId" uuid NOT NULL,
        "BannedById" uuid NOT NULL,
        "Reason" character varying(1000),
        "CreatedAt" timestamp with time zone NOT NULL,
        "ExpiresAt" timestamp with time zone,
        "RevokedAt" timestamp with time zone,
        CONSTRAINT "PK_CommunityBans" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_CommunityBans_Communities_CommunityId" FOREIGN KEY ("CommunityId") REFERENCES "Communities" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_CommunityBans_Users_BannedById" FOREIGN KEY ("BannedById") REFERENCES "Users" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_CommunityBans_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "CommunityMembers" (
        "CommunityId" uuid NOT NULL,
        "UserId" uuid NOT NULL,
        "Status" character varying(20) NOT NULL DEFAULT 'ACTIVE',
        "RequestedAt" timestamp with time zone,
        "JoinedAt" timestamp with time zone,
        "LeftAt" timestamp with time zone,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_CommunityMembers" PRIMARY KEY ("CommunityId", "UserId"),
        CONSTRAINT "FK_CommunityMembers_Communities_CommunityId" FOREIGN KEY ("CommunityId") REFERENCES "Communities" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_CommunityMembers_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "CommunityRoles" (
        "Id" uuid NOT NULL,
        "CommunityId" uuid NOT NULL,
        "Name" character varying(50) NOT NULL,
        "Position" integer NOT NULL,
        "IsDefault" boolean NOT NULL DEFAULT FALSE,
        CONSTRAINT "PK_CommunityRoles" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_CommunityRoles_Communities_CommunityId" FOREIGN KEY ("CommunityId") REFERENCES "Communities" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "Posts" (
        "Id" uuid NOT NULL,
        "AuthorId" uuid NOT NULL,
        "CommunityId" uuid,
        "Content" character varying(10000),
        "Visibility" character varying(20) NOT NULL,
        "Status" character varying(20) NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        "DeletedAt" timestamp with time zone,
        CONSTRAINT "PK_Posts" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_Posts_Communities_CommunityId" FOREIGN KEY ("CommunityId") REFERENCES "Communities" ("Id") ON DELETE SET NULL,
        CONSTRAINT "FK_Posts_Users_AuthorId" FOREIGN KEY ("AuthorId") REFERENCES "Users" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "Rooms" (
        "Id" uuid NOT NULL,
        "CommunityId" uuid NOT NULL,
        "Name" character varying(100) NOT NULL,
        "Description" character varying(1000),
        "Type" character varying(20) NOT NULL,
        "Position" integer NOT NULL,
        "IsPublic" boolean NOT NULL DEFAULT TRUE,
        "Status" character varying(20) NOT NULL DEFAULT 'ACTIVE',
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        CONSTRAINT "PK_Rooms" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_Rooms_Communities_CommunityId" FOREIGN KEY ("CommunityId") REFERENCES "Communities" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "DirectMessageAttachments" (
        "Id" uuid NOT NULL,
        "DirectMessageId" uuid NOT NULL,
        "Url" text NOT NULL,
        "FileType" character varying(50) NOT NULL,
        "FileName" character varying(255),
        "FileSize" bigint,
        "CreatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_DirectMessageAttachments" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_DirectMessageAttachments_DirectMessages_DirectMessageId" FOREIGN KEY ("DirectMessageId") REFERENCES "DirectMessages" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "MessageReactions" (
        "MessageId" uuid NOT NULL,
        "UserId" uuid NOT NULL,
        "Type" character varying(20) NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_MessageReactions" PRIMARY KEY ("MessageId", "UserId"),
        CONSTRAINT "FK_MessageReactions_DirectMessages_MessageId" FOREIGN KEY ("MessageId") REFERENCES "DirectMessages" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_MessageReactions_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "ModerationActions" (
        "Id" uuid NOT NULL,
        "ReportId" uuid NOT NULL,
        "ModeratorId" uuid NOT NULL,
        "ActionType" character varying(50) NOT NULL,
        "Note" character varying(2000),
        "CreatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_ModerationActions" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_ModerationActions_Reports_ReportId" FOREIGN KEY ("ReportId") REFERENCES "Reports" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_ModerationActions_Users_ModeratorId" FOREIGN KEY ("ModeratorId") REFERENCES "Users" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "CommunityMemberRoles" (
        "CommunityId" uuid NOT NULL,
        "UserId" uuid NOT NULL,
        "RoleId" uuid NOT NULL,
        CONSTRAINT "PK_CommunityMemberRoles" PRIMARY KEY ("CommunityId", "UserId", "RoleId"),
        CONSTRAINT "FK_CommunityMemberRoles_CommunityMembers_CommunityId_UserId" FOREIGN KEY ("CommunityId", "UserId") REFERENCES "CommunityMembers" ("CommunityId", "UserId") ON DELETE CASCADE,
        CONSTRAINT "FK_CommunityMemberRoles_CommunityRoles_RoleId" FOREIGN KEY ("RoleId") REFERENCES "CommunityRoles" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "RolePermissions" (
        "RoleId" uuid NOT NULL,
        "PermissionId" uuid NOT NULL,
        CONSTRAINT "PK_RolePermissions" PRIMARY KEY ("RoleId", "PermissionId"),
        CONSTRAINT "FK_RolePermissions_CommunityRoles_RoleId" FOREIGN KEY ("RoleId") REFERENCES "CommunityRoles" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_RolePermissions_Permissions_PermissionId" FOREIGN KEY ("PermissionId") REFERENCES "Permissions" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "Bookmarks" (
        "UserId" uuid NOT NULL,
        "PostId" uuid NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_Bookmarks" PRIMARY KEY ("UserId", "PostId"),
        CONSTRAINT "FK_Bookmarks_Posts_PostId" FOREIGN KEY ("PostId") REFERENCES "Posts" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_Bookmarks_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "Comments" (
        "Id" uuid NOT NULL,
        "PostId" uuid NOT NULL,
        "AuthorId" uuid NOT NULL,
        "ParentCommentId" uuid,
        "Content" character varying(5000) NOT NULL,
        "Status" character varying(20) NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        "DeletedAt" timestamp with time zone,
        CONSTRAINT "PK_Comments" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_Comments_Comments_ParentCommentId" FOREIGN KEY ("ParentCommentId") REFERENCES "Comments" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_Comments_Posts_PostId" FOREIGN KEY ("PostId") REFERENCES "Posts" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_Comments_Users_AuthorId" FOREIGN KEY ("AuthorId") REFERENCES "Users" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "PostMedia" (
        "Id" uuid NOT NULL,
        "PostId" uuid NOT NULL,
        "Url" text NOT NULL,
        "MediaType" character varying(20) NOT NULL,
        "Position" integer NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_PostMedia" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_PostMedia_Posts_PostId" FOREIGN KEY ("PostId") REFERENCES "Posts" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "PostReactions" (
        "PostId" uuid NOT NULL,
        "UserId" uuid NOT NULL,
        "Type" character varying(20) NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_PostReactions" PRIMARY KEY ("PostId", "UserId"),
        CONSTRAINT "FK_PostReactions_Posts_PostId" FOREIGN KEY ("PostId") REFERENCES "Posts" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_PostReactions_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "RoomMembers" (
        "RoomId" uuid NOT NULL,
        "UserId" uuid NOT NULL,
        "JoinedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_RoomMembers" PRIMARY KEY ("RoomId", "UserId"),
        CONSTRAINT "FK_RoomMembers_Rooms_RoomId" FOREIGN KEY ("RoomId") REFERENCES "Rooms" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_RoomMembers_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "RoomMessages" (
        "Id" uuid NOT NULL,
        "RoomId" uuid NOT NULL,
        "SenderId" uuid NOT NULL,
        "ReplyToMessageId" uuid,
        "Content" character varying(5000),
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone,
        "DeletedAt" timestamp with time zone,
        CONSTRAINT "PK_RoomMessages" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_RoomMessages_RoomMessages_ReplyToMessageId" FOREIGN KEY ("ReplyToMessageId") REFERENCES "RoomMessages" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_RoomMessages_Rooms_RoomId" FOREIGN KEY ("RoomId") REFERENCES "Rooms" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_RoomMessages_Users_SenderId" FOREIGN KEY ("SenderId") REFERENCES "Users" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "RoomRolePermissions" (
        "RoomId" uuid NOT NULL,
        "RoleId" uuid NOT NULL,
        "PermissionId" uuid NOT NULL,
        "IsAllowed" boolean NOT NULL,
        CONSTRAINT "PK_RoomRolePermissions" PRIMARY KEY ("RoomId", "RoleId", "PermissionId"),
        CONSTRAINT "FK_RoomRolePermissions_CommunityRoles_RoleId" FOREIGN KEY ("RoleId") REFERENCES "CommunityRoles" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_RoomRolePermissions_Permissions_PermissionId" FOREIGN KEY ("PermissionId") REFERENCES "Permissions" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_RoomRolePermissions_Rooms_RoomId" FOREIGN KEY ("RoomId") REFERENCES "Rooms" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "CommentReactions" (
        "CommentId" uuid NOT NULL,
        "UserId" uuid NOT NULL,
        "Type" character varying(20) NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_CommentReactions" PRIMARY KEY ("CommentId", "UserId"),
        CONSTRAINT "FK_CommentReactions_Comments_CommentId" FOREIGN KEY ("CommentId") REFERENCES "Comments" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_CommentReactions_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE TABLE "RoomMessageAttachments" (
        "Id" uuid NOT NULL,
        "RoomMessageId" uuid NOT NULL,
        "Url" text NOT NULL,
        "FileType" character varying(50) NOT NULL,
        "FileName" character varying(255),
        "FileSize" bigint,
        "CreatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_RoomMessageAttachments" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_RoomMessageAttachments_RoomMessages_RoomMessageId" FOREIGN KEY ("RoomMessageId") REFERENCES "RoomMessages" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_Bookmarks_PostId" ON "Bookmarks" ("PostId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_CommentReactions_UserId" ON "CommentReactions" ("UserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_Comments_AuthorId" ON "Comments" ("AuthorId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_Comments_ParentCommentId" ON "Comments" ("ParentCommentId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_Comments_PostId" ON "Comments" ("PostId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_Communities_OwnerId" ON "Communities" ("OwnerId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE UNIQUE INDEX "IX_Communities_Slug" ON "Communities" ("Slug");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_CommunityBans_BannedById" ON "CommunityBans" ("BannedById");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_CommunityBans_CommunityId_UserId" ON "CommunityBans" ("CommunityId", "UserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_CommunityBans_UserId" ON "CommunityBans" ("UserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_CommunityMemberRoles_RoleId" ON "CommunityMemberRoles" ("RoleId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_CommunityMembers_CommunityId_Status" ON "CommunityMembers" ("CommunityId", "Status");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_CommunityMembers_UserId" ON "CommunityMembers" ("UserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE UNIQUE INDEX "IX_CommunityRoles_CommunityId_Name" ON "CommunityRoles" ("CommunityId", "Name");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_ConversationMembers_UserId" ON "ConversationMembers" ("UserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_DirectMessageAttachments_DirectMessageId" ON "DirectMessageAttachments" ("DirectMessageId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_DirectMessages_ConversationId" ON "DirectMessages" ("ConversationId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_DirectMessages_ReplyToMessageId" ON "DirectMessages" ("ReplyToMessageId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_DirectMessages_SenderId" ON "DirectMessages" ("SenderId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE UNIQUE INDEX "IX_EmailVerifications_TokenHash" ON "EmailVerifications" ("TokenHash");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_EmailVerifications_UserId" ON "EmailVerifications" ("UserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_Follows_FollowingId" ON "Follows" ("FollowingId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_FriendRequests_ReceiverId" ON "FriendRequests" ("ReceiverId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_FriendRequests_SenderId_ReceiverId" ON "FriendRequests" ("SenderId", "ReceiverId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_MessageReactions_UserId" ON "MessageReactions" ("UserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_ModerationActions_ModeratorId" ON "ModerationActions" ("ModeratorId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_ModerationActions_ReportId" ON "ModerationActions" ("ReportId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_Notifications_ActorId" ON "Notifications" ("ActorId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_Notifications_UserId_IsRead_CreatedAt" ON "Notifications" ("UserId", "IsRead", "CreatedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE UNIQUE INDEX "IX_PasswordResets_TokenHash" ON "PasswordResets" ("TokenHash");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_PasswordResets_UserId" ON "PasswordResets" ("UserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE UNIQUE INDEX "IX_Permissions_Code" ON "Permissions" ("Code");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_PostMedia_PostId" ON "PostMedia" ("PostId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_PostReactions_UserId" ON "PostReactions" ("UserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_Posts_AuthorId" ON "Posts" ("AuthorId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_Posts_CommunityId" ON "Posts" ("CommunityId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE UNIQUE INDEX "IX_RefreshTokens_Token" ON "RefreshTokens" ("Token");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_RefreshTokens_UserId" ON "RefreshTokens" ("UserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_Reports_ReporterId" ON "Reports" ("ReporterId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_Reports_TargetType_TargetId" ON "Reports" ("TargetType", "TargetId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_RolePermissions_PermissionId" ON "RolePermissions" ("PermissionId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_RoomMembers_UserId" ON "RoomMembers" ("UserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_RoomMessageAttachments_RoomMessageId" ON "RoomMessageAttachments" ("RoomMessageId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_RoomMessages_ReplyToMessageId" ON "RoomMessages" ("ReplyToMessageId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_RoomMessages_RoomId" ON "RoomMessages" ("RoomId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_RoomMessages_SenderId" ON "RoomMessages" ("SenderId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_RoomRolePermissions_PermissionId" ON "RoomRolePermissions" ("PermissionId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_RoomRolePermissions_RoleId" ON "RoomRolePermissions" ("RoleId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE UNIQUE INDEX "IX_Rooms_CommunityId_Name" ON "Rooms" ("CommunityId", "Name");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_Rooms_CommunityId_Position" ON "Rooms" ("CommunityId", "Position");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE INDEX "IX_UserBlocks_BlockedId" ON "UserBlocks" ("BlockedId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE UNIQUE INDEX "IX_Users_Email" ON "Users" ("Email");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    CREATE UNIQUE INDEX "IX_Users_Username" ON "Users" ("Username");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261119073233_InitialCreate') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261119073233_InitialCreate', '8.0.34');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261120090000_QuarantineContent') THEN
    ALTER TABLE "Posts" ADD "QuarantinedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261120090000_QuarantineContent') THEN
    ALTER TABLE "Comments" ADD "QuarantinedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261120090000_QuarantineContent') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261120090000_QuarantineContent', '8.0.34');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121013756_M4RealtimeOutbox') THEN
    CREATE TABLE "RealtimeOutboxMessages" (
        "Id" uuid NOT NULL,
        "EventType" character varying(120) NOT NULL,
        "Version" integer NOT NULL,
        "PayloadJson" text NOT NULL,
        "RecipientUserIdsJson" text NOT NULL,
        "CreatedAtUtc" timestamp with time zone NOT NULL,
        "DispatchedAtUtc" timestamp with time zone,
        "NextAttemptAtUtc" timestamp with time zone,
        "Attempts" integer NOT NULL,
        "LastError" character varying(2000),
        CONSTRAINT "PK_RealtimeOutboxMessages" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121013756_M4RealtimeOutbox') THEN
    CREATE INDEX "IX_RealtimeOutboxMessages_DispatchedAtUtc_NextAttemptAtUtc_Cre~" ON "RealtimeOutboxMessages" ("DispatchedAtUtc", "NextAttemptAtUtc", "CreatedAtUtc");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121013756_M4RealtimeOutbox') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261121013756_M4RealtimeOutbox', '8.0.34');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121064318_M4G2RoomMessaging') THEN
    DROP INDEX "IX_RoomMessages_RoomId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121064318_M4G2RoomMessaging') THEN
    ALTER TABLE "RoomMessages" ADD "QuarantinedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121064318_M4G2RoomMessaging') THEN
    ALTER TABLE "RoomMessageAttachments" ALTER COLUMN "Url" DROP NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121064318_M4G2RoomMessaging') THEN
    ALTER TABLE "RoomMessageAttachments" ADD "StorageKey" character varying(1024);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121064318_M4G2RoomMessaging') THEN
    CREATE TABLE "RoomMessagePins" (
        "RoomId" uuid NOT NULL,
        "MessageId" uuid NOT NULL,
        "PinnedById" uuid NOT NULL,
        "PinnedAt" timestamp with time zone NOT NULL,
        "RemovedAt" timestamp with time zone,
        "QuarantinedAt" timestamp with time zone,
        CONSTRAINT "PK_RoomMessagePins" PRIMARY KEY ("RoomId", "MessageId"),
        CONSTRAINT "FK_RoomMessagePins_RoomMessages_MessageId" FOREIGN KEY ("MessageId") REFERENCES "RoomMessages" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_RoomMessagePins_Rooms_RoomId" FOREIGN KEY ("RoomId") REFERENCES "Rooms" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_RoomMessagePins_Users_PinnedById" FOREIGN KEY ("PinnedById") REFERENCES "Users" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121064318_M4G2RoomMessaging') THEN
    CREATE TABLE "RoomMessageReactions" (
        "MessageId" uuid NOT NULL,
        "UserId" uuid NOT NULL,
        "Type" character varying(20) NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "QuarantinedAt" timestamp with time zone,
        CONSTRAINT "PK_RoomMessageReactions" PRIMARY KEY ("MessageId", "UserId"),
        CONSTRAINT "FK_RoomMessageReactions_RoomMessages_MessageId" FOREIGN KEY ("MessageId") REFERENCES "RoomMessages" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_RoomMessageReactions_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121064318_M4G2RoomMessaging') THEN
    CREATE TABLE "RoomReadStates" (
        "RoomId" uuid NOT NULL,
        "UserId" uuid NOT NULL,
        "LastReadMessageId" uuid,
        "LastReadCreatedAt" timestamp with time zone,
        "UpdatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_RoomReadStates" PRIMARY KEY ("RoomId", "UserId"),
        CONSTRAINT "FK_RoomReadStates_RoomMessages_LastReadMessageId" FOREIGN KEY ("LastReadMessageId") REFERENCES "RoomMessages" ("Id") ON DELETE SET NULL,
        CONSTRAINT "FK_RoomReadStates_Rooms_RoomId" FOREIGN KEY ("RoomId") REFERENCES "Rooms" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_RoomReadStates_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121064318_M4G2RoomMessaging') THEN
    CREATE INDEX "IX_RoomMessages_RoomId_CreatedAt_Id" ON "RoomMessages" ("RoomId", "CreatedAt", "Id");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121064318_M4G2RoomMessaging') THEN
    CREATE INDEX "IX_RoomMessagePins_MessageId" ON "RoomMessagePins" ("MessageId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121064318_M4G2RoomMessaging') THEN
    CREATE INDEX "IX_RoomMessagePins_PinnedById" ON "RoomMessagePins" ("PinnedById");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121064318_M4G2RoomMessaging') THEN
    CREATE INDEX "IX_RoomMessagePins_RoomId_RemovedAt_QuarantinedAt" ON "RoomMessagePins" ("RoomId", "RemovedAt", "QuarantinedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121064318_M4G2RoomMessaging') THEN
    CREATE INDEX "IX_RoomMessageReactions_MessageId_QuarantinedAt" ON "RoomMessageReactions" ("MessageId", "QuarantinedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121064318_M4G2RoomMessaging') THEN
    CREATE INDEX "IX_RoomMessageReactions_UserId" ON "RoomMessageReactions" ("UserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121064318_M4G2RoomMessaging') THEN
    CREATE INDEX "IX_RoomReadStates_LastReadMessageId" ON "RoomReadStates" ("LastReadMessageId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121064318_M4G2RoomMessaging') THEN
    CREATE INDEX "IX_RoomReadStates_UserId" ON "RoomReadStates" ("UserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121064318_M4G2RoomMessaging') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261121064318_M4G2RoomMessaging', '8.0.34');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121070051_M4G2NotificationSuppression') THEN
    ALTER TABLE "Notifications" ADD "SuppressedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121070051_M4G2NotificationSuppression') THEN
    CREATE INDEX "IX_Notifications_ReferenceType_ReferenceId_SuppressedAt" ON "Notifications" ("ReferenceType", "ReferenceId", "SuppressedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121070051_M4G2NotificationSuppression') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261121070051_M4G2NotificationSuppression', '8.0.34');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121100000_PostMediaStorageKeys') THEN
    ALTER TABLE "PostMedia" RENAME COLUMN "Url" TO "LegacyUrl";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121100000_PostMediaStorageKeys') THEN
    ALTER TABLE "PostMedia" ALTER COLUMN "LegacyUrl" TYPE text;
    ALTER TABLE "PostMedia" ALTER COLUMN "LegacyUrl" DROP NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121100000_PostMediaStorageKeys') THEN
    ALTER TABLE "PostMedia" ADD "StorageKey" character varying(256);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121100000_PostMediaStorageKeys') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261121100000_PostMediaStorageKeys', '8.0.34');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121110001_M4RealtimeOutboxLease') THEN
    DROP INDEX "IX_RealtimeOutboxMessages_DispatchedAtUtc_NextAttemptAtUtc_Cre~";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121110001_M4RealtimeOutboxLease') THEN
    ALTER TABLE "RealtimeOutboxMessages" ADD "ProcessingUntilUtc" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121110001_M4RealtimeOutboxLease') THEN
    CREATE INDEX "IX_RealtimeOutboxMessages_DispatchedAtUtc_ProcessingUntilUtc_N~" ON "RealtimeOutboxMessages" ("DispatchedAtUtc", "ProcessingUntilUtc", "NextAttemptAtUtc", "CreatedAtUtc");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261121110001_M4RealtimeOutboxLease') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261121110001_M4RealtimeOutboxLease', '8.0.34');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261127180850_M4ReactionQuarantine') THEN
    ALTER TABLE "PostReactions" ADD "QuarantinedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261127180850_M4ReactionQuarantine') THEN
    ALTER TABLE "CommentReactions" ADD "QuarantinedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261127180850_M4ReactionQuarantine') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261127180850_M4ReactionQuarantine', '8.0.34');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129180323_M5DirectMessaging') THEN
    ALTER TABLE "Conversations" ADD "DirectPairKey" character varying(73);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129180323_M5DirectMessaging') THEN
    ALTER TABLE "Conversations" ADD "LastMessageAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129180323_M5DirectMessaging') THEN
    ALTER TABLE "ConversationMembers" ADD "LastReadAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129180323_M5DirectMessaging') THEN
    CREATE UNIQUE INDEX "IX_Conversations_DirectPairKey" ON "Conversations" ("DirectPairKey");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129180323_M5DirectMessaging') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261129180323_M5DirectMessaging', '8.0.34');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129185111_P12GroupConversations') THEN
    ALTER TABLE "ConversationMembers" ADD "Role" character varying(20) NOT NULL DEFAULT 'MEMBER';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261129185111_P12GroupConversations') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261129185111_P12GroupConversations', '8.0.34');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130120000_P14GroupVoiceCalls') THEN
    CREATE TABLE "GroupCalls" (
        "Id" uuid NOT NULL,
        "ConversationId" uuid NOT NULL,
        "LiveKitRoomName" character varying(100) NOT NULL,
        "CreatedByUserId" uuid NOT NULL,
        "StartedAt" timestamp with time zone NOT NULL,
        "EndedAt" timestamp with time zone,
        "Status" character varying(20) NOT NULL,
        CONSTRAINT "PK_GroupCalls" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130120000_P14GroupVoiceCalls') THEN
    CREATE TABLE "GroupCallParticipants" (
        "CallId" uuid NOT NULL,
        "UserId" uuid NOT NULL,
        "JoinedAt" timestamp with time zone NOT NULL,
        "LeftAt" timestamp with time zone,
        CONSTRAINT "PK_GroupCallParticipants" PRIMARY KEY ("CallId", "UserId"),
        CONSTRAINT "FK_GroupCallParticipants_GroupCalls_CallId" FOREIGN KEY ("CallId") REFERENCES "GroupCalls" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130120000_P14GroupVoiceCalls') THEN
    CREATE UNIQUE INDEX "IX_GroupCalls_ConversationId" ON "GroupCalls" ("ConversationId") WHERE "Status" = 'ACTIVE';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130120000_P14GroupVoiceCalls') THEN
    CREATE INDEX "IX_GroupCallParticipants_CallId_LeftAt" ON "GroupCallParticipants" ("CallId", "LeftAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130120000_P14GroupVoiceCalls') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261130120000_P14GroupVoiceCalls', '8.0.34');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130130000_P15PersistUserLastSeen') THEN
    ALTER TABLE "Users" ADD "LastSeenAtUtc" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130130000_P15PersistUserLastSeen') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261130130000_P15PersistUserLastSeen', '8.0.34');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130140000_P16NotificationCenter') THEN
    ALTER TABLE "Notifications" ADD "DeduplicationKey" character varying(200);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130140000_P16NotificationCenter') THEN
    CREATE UNIQUE INDEX "IX_Notifications_DeduplicationKey" ON "Notifications" ("DeduplicationKey");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130140000_P16NotificationCenter') THEN
    CREATE INDEX "IX_Notifications_UserId_CreatedAt" ON "Notifications" ("UserId", "CreatedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130140000_P16NotificationCenter') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261130140000_P16NotificationCenter', '8.0.34');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130140011_P171ModeratorAuthorization') THEN
    DROP INDEX "IX_Reports_ReporterId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130140011_P171ModeratorAuthorization') THEN
    ALTER TABLE "Users" ADD "GlobalRole" character varying(20) NOT NULL DEFAULT 'USER';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130140011_P171ModeratorAuthorization') THEN
    ALTER TABLE "Users" ADD "SuspendedUntil" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130140011_P171ModeratorAuthorization') THEN
    CREATE TABLE "GlobalRoleChanges" (
        "Id" uuid NOT NULL,
        "ActorId" uuid NOT NULL,
        "TargetUserId" uuid NOT NULL,
        "PreviousRole" character varying(20) NOT NULL,
        "NewRole" character varying(20) NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_GlobalRoleChanges" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_GlobalRoleChanges_Users_ActorId" FOREIGN KEY ("ActorId") REFERENCES "Users" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_GlobalRoleChanges_Users_TargetUserId" FOREIGN KEY ("TargetUserId") REFERENCES "Users" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130140011_P171ModeratorAuthorization') THEN
    CREATE INDEX "IX_GlobalRoleChanges_ActorId" ON "GlobalRoleChanges" ("ActorId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130140011_P171ModeratorAuthorization') THEN
    CREATE INDEX "IX_GlobalRoleChanges_TargetUserId_CreatedAt" ON "GlobalRoleChanges" ("TargetUserId", "CreatedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130140011_P171ModeratorAuthorization') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261130140011_P171ModeratorAuthorization', '8.0.34');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130150000_P17ReportingModeration') THEN
    ALTER TABLE "Reports" ADD "AssignedModeratorId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130150000_P17ReportingModeration') THEN
    ALTER TABLE "Reports" ADD "UpdatedAt" timestamp with time zone NOT NULL DEFAULT (CURRENT_TIMESTAMP);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130150000_P17ReportingModeration') THEN
    ALTER TABLE "Reports" ADD "ResolutionDetails" character varying(2000);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130150000_P17ReportingModeration') THEN
    ALTER TABLE "ModerationActions" ADD "PreviousState" character varying(100);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130150000_P17ReportingModeration') THEN
    ALTER TABLE "ModerationActions" ADD "NewState" character varying(100);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130150000_P17ReportingModeration') THEN
    CREATE INDEX "IX_Reports_AssignedModeratorId" ON "Reports" ("AssignedModeratorId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130150000_P17ReportingModeration') THEN
    CREATE UNIQUE INDEX "IX_Reports_ReporterId_TargetType_TargetId" ON "Reports" ("ReporterId", "TargetType", "TargetId") WHERE "Status" IN ('PENDING', 'UNDER_REVIEW', 'ESCALATED');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130150000_P17ReportingModeration') THEN
    CREATE INDEX "IX_Reports_Status_CreatedAt" ON "Reports" ("Status", "CreatedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130150000_P17ReportingModeration') THEN
    ALTER TABLE "Reports" ADD CONSTRAINT "FK_Reports_Users_AssignedModeratorId" FOREIGN KEY ("AssignedModeratorId") REFERENCES "Users" ("Id") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130150000_P17ReportingModeration') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261130150000_P17ReportingModeration', '8.0.34');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130160000_P18IntegrationConstraints') THEN
    CREATE INDEX "IX_GroupCalls_CreatedByUserId" ON "GroupCalls" ("CreatedByUserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130160000_P18IntegrationConstraints') THEN
    CREATE INDEX "IX_GroupCallParticipants_UserId" ON "GroupCallParticipants" ("UserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130160000_P18IntegrationConstraints') THEN
    ALTER TABLE "GroupCalls" ADD CONSTRAINT "FK_GroupCalls_Conversations_ConversationId" FOREIGN KEY ("ConversationId") REFERENCES "Conversations" ("Id") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130160000_P18IntegrationConstraints') THEN
    ALTER TABLE "GroupCalls" ADD CONSTRAINT "FK_GroupCalls_Users_CreatedByUserId" FOREIGN KEY ("CreatedByUserId") REFERENCES "Users" ("Id") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130160000_P18IntegrationConstraints') THEN
    ALTER TABLE "GroupCallParticipants" ADD CONSTRAINT "FK_GroupCallParticipants_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261130160000_P18IntegrationConstraints') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261130160000_P18IntegrationConstraints', '8.0.34');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261203062140_PrivateAudioCalls') THEN
    CREATE TABLE "PrivateCalls" (
        "Id" uuid NOT NULL,
        "ConversationId" uuid NOT NULL,
        "CallerId" uuid NOT NULL,
        "CalleeId" uuid NOT NULL,
        "LiveKitRoomName" character varying(100) NOT NULL,
        "Status" character varying(20) NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "LastActivityAt" timestamp with time zone NOT NULL,
        "ExpiresAt" timestamp with time zone NOT NULL,
        "AcceptedAt" timestamp with time zone,
        "ConnectedAt" timestamp with time zone,
        "EndedAt" timestamp with time zone,
        CONSTRAINT "PK_PrivateCalls" PRIMARY KEY ("Id"),
        CONSTRAINT "CK_PrivateCalls_DistinctParticipants" CHECK ("CallerId" <> "CalleeId"),
        CONSTRAINT "CK_PrivateCalls_Status" CHECK ("Status" IN ('RINGING','CONNECTING','CONNECTED','REJECTED','CANCELLED','ENDED','MISSED','FAILED')),
        CONSTRAINT "FK_PrivateCalls_Conversations_ConversationId" FOREIGN KEY ("ConversationId") REFERENCES "Conversations" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_PrivateCalls_Users_CalleeId" FOREIGN KEY ("CalleeId") REFERENCES "Users" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_PrivateCalls_Users_CallerId" FOREIGN KEY ("CallerId") REFERENCES "Users" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261203062140_PrivateAudioCalls') THEN
    CREATE INDEX "IX_PrivateCalls_CalleeId_CreatedAt" ON "PrivateCalls" ("CalleeId", "CreatedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261203062140_PrivateAudioCalls') THEN
    CREATE INDEX "IX_PrivateCalls_CallerId_CreatedAt" ON "PrivateCalls" ("CallerId", "CreatedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261203062140_PrivateAudioCalls') THEN
    CREATE INDEX "IX_PrivateCalls_ConversationId" ON "PrivateCalls" ("ConversationId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261203062140_PrivateAudioCalls') THEN
    CREATE UNIQUE INDEX "IX_PrivateCalls_LiveKitRoomName" ON "PrivateCalls" ("LiveKitRoomName");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261203062140_PrivateAudioCalls') THEN
    CREATE INDEX "IX_PrivateCalls_Status_ExpiresAt" ON "PrivateCalls" ("Status", "ExpiresAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261203062140_PrivateAudioCalls') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261203062140_PrivateAudioCalls', '8.0.34');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261203090000_M5VoiceSessions') THEN
    CREATE TABLE "VoiceSessions" (
        "Id" uuid NOT NULL,
        "UserId" uuid NOT NULL,
        "DeviceInstanceId" character varying(100) NOT NULL,
        "SessionType" character varying(20) NOT NULL,
        "ResourceId" uuid NOT NULL,
        "LiveKitRoomName" character varying(100) NOT NULL,
        "ParticipantIdentity" character varying(150) NOT NULL,
        "MicrophoneDesired" boolean NOT NULL,
        "MicrophoneEffective" boolean NOT NULL,
        "Status" character varying(20) NOT NULL,
        "LeaseExpiresAt" timestamp with time zone NOT NULL,
        "LastHeartbeatAt" timestamp with time zone NOT NULL,
        "Version" bigint NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_VoiceSessions" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261203090000_M5VoiceSessions') THEN
    CREATE INDEX "IX_VoiceSessions_UserId_Status_LeaseExpiresAt" ON "VoiceSessions" ("UserId", "Status", "LeaseExpiresAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261203090000_M5VoiceSessions') THEN
    CREATE UNIQUE INDEX "IX_VoiceSessions_UserId_DeviceInstanceId_ResourceId" ON "VoiceSessions" ("UserId", "DeviceInstanceId", "ResourceId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261203090000_M5VoiceSessions') THEN
    CREATE UNIQUE INDEX "IX_VoiceSessions_ParticipantIdentity" ON "VoiceSessions" ("ParticipantIdentity");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261203090000_M5VoiceSessions') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261203090000_M5VoiceSessions', '8.0.34');
    END IF;
END $EF$;
COMMIT;

