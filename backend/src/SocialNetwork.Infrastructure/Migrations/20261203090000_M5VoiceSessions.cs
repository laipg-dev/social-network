using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using SocialNetwork.Infrastructure.Persistence;

#nullable disable

namespace SocialNetwork.Infrastructure.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20261203090000_M5VoiceSessions")]
    public partial class M5VoiceSessions : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "VoiceSessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    DeviceInstanceId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SessionType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ResourceId = table.Column<Guid>(type: "uuid", nullable: false),
                    LiveKitRoomName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ParticipantIdentity = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    MicrophoneDesired = table.Column<bool>(type: "boolean", nullable: false),
                    MicrophoneEffective = table.Column<bool>(type: "boolean", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    LeaseExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastHeartbeatAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                }, constraints: table => table.PrimaryKey("PK_VoiceSessions", x => x.Id));

            migrationBuilder.CreateIndex("IX_VoiceSessions_UserId_Status_LeaseExpiresAt", "VoiceSessions", new[] { "UserId", "Status", "LeaseExpiresAt" });
            migrationBuilder.CreateIndex("IX_VoiceSessions_UserId_DeviceInstanceId_ResourceId", "VoiceSessions", new[] { "UserId", "DeviceInstanceId", "ResourceId" }, unique: true);
            migrationBuilder.CreateIndex("IX_VoiceSessions_ParticipantIdentity", "VoiceSessions", "ParticipantIdentity", unique: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("VoiceSessions");
    }
}
