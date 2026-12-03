using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SocialNetwork.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PrivateAudioCalls : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PrivateCalls",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                    CallerId = table.Column<Guid>(type: "uuid", nullable: false),
                    CalleeId = table.Column<Guid>(type: "uuid", nullable: false),
                    LiveKitRoomName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastActivityAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    AcceptedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ConnectedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    EndedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrivateCalls", x => x.Id);
                    table.CheckConstraint("CK_PrivateCalls_DistinctParticipants", "\"CallerId\" <> \"CalleeId\"");
                    table.CheckConstraint("CK_PrivateCalls_Status", "\"Status\" IN ('RINGING','CONNECTING','CONNECTED','REJECTED','CANCELLED','ENDED','MISSED','FAILED')");
                    table.ForeignKey(
                        name: "FK_PrivateCalls_Conversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "Conversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PrivateCalls_Users_CalleeId",
                        column: x => x.CalleeId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PrivateCalls_Users_CallerId",
                        column: x => x.CallerId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PrivateCalls_CalleeId_CreatedAt",
                table: "PrivateCalls",
                columns: new[] { "CalleeId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PrivateCalls_CallerId_CreatedAt",
                table: "PrivateCalls",
                columns: new[] { "CallerId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PrivateCalls_ConversationId",
                table: "PrivateCalls",
                column: "ConversationId");

            migrationBuilder.CreateIndex(
                name: "IX_PrivateCalls_LiveKitRoomName",
                table: "PrivateCalls",
                column: "LiveKitRoomName",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PrivateCalls_Status_ExpiresAt",
                table: "PrivateCalls",
                columns: new[] { "Status", "ExpiresAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PrivateCalls");
        }
    }
}
