using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SocialNetwork.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class M4G2RoomMessaging : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_RoomMessages_RoomId",
                table: "RoomMessages");

            migrationBuilder.AddColumn<DateTime>(
                name: "QuarantinedAt",
                table: "RoomMessages",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Url",
                table: "RoomMessageAttachments",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AddColumn<string>(
                name: "StorageKey",
                table: "RoomMessageAttachments",
                type: "character varying(1024)",
                maxLength: 1024,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "RoomMessagePins",
                columns: table => new
                {
                    RoomId = table.Column<Guid>(type: "uuid", nullable: false),
                    MessageId = table.Column<Guid>(type: "uuid", nullable: false),
                    PinnedById = table.Column<Guid>(type: "uuid", nullable: false),
                    PinnedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RemovedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    QuarantinedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RoomMessagePins", x => new { x.RoomId, x.MessageId });
                    table.ForeignKey(
                        name: "FK_RoomMessagePins_RoomMessages_MessageId",
                        column: x => x.MessageId,
                        principalTable: "RoomMessages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_RoomMessagePins_Rooms_RoomId",
                        column: x => x.RoomId,
                        principalTable: "Rooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_RoomMessagePins_Users_PinnedById",
                        column: x => x.PinnedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RoomMessageReactions",
                columns: table => new
                {
                    MessageId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    QuarantinedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RoomMessageReactions", x => new { x.MessageId, x.UserId });
                    table.ForeignKey(
                        name: "FK_RoomMessageReactions_RoomMessages_MessageId",
                        column: x => x.MessageId,
                        principalTable: "RoomMessages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_RoomMessageReactions_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RoomReadStates",
                columns: table => new
                {
                    RoomId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    LastReadMessageId = table.Column<Guid>(type: "uuid", nullable: true),
                    LastReadCreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RoomReadStates", x => new { x.RoomId, x.UserId });
                    table.ForeignKey(
                        name: "FK_RoomReadStates_RoomMessages_LastReadMessageId",
                        column: x => x.LastReadMessageId,
                        principalTable: "RoomMessages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_RoomReadStates_Rooms_RoomId",
                        column: x => x.RoomId,
                        principalTable: "Rooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_RoomReadStates_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RoomMessages_RoomId_CreatedAt_Id",
                table: "RoomMessages",
                columns: new[] { "RoomId", "CreatedAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_RoomMessagePins_MessageId",
                table: "RoomMessagePins",
                column: "MessageId");

            migrationBuilder.CreateIndex(
                name: "IX_RoomMessagePins_PinnedById",
                table: "RoomMessagePins",
                column: "PinnedById");

            migrationBuilder.CreateIndex(
                name: "IX_RoomMessagePins_RoomId_RemovedAt_QuarantinedAt",
                table: "RoomMessagePins",
                columns: new[] { "RoomId", "RemovedAt", "QuarantinedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_RoomMessageReactions_MessageId_QuarantinedAt",
                table: "RoomMessageReactions",
                columns: new[] { "MessageId", "QuarantinedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_RoomMessageReactions_UserId",
                table: "RoomMessageReactions",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_RoomReadStates_LastReadMessageId",
                table: "RoomReadStates",
                column: "LastReadMessageId");

            migrationBuilder.CreateIndex(
                name: "IX_RoomReadStates_UserId",
                table: "RoomReadStates",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RoomMessagePins");

            migrationBuilder.DropTable(
                name: "RoomMessageReactions");

            migrationBuilder.DropTable(
                name: "RoomReadStates");

            migrationBuilder.DropIndex(
                name: "IX_RoomMessages_RoomId_CreatedAt_Id",
                table: "RoomMessages");

            migrationBuilder.DropColumn(
                name: "QuarantinedAt",
                table: "RoomMessages");

            migrationBuilder.DropColumn(
                name: "StorageKey",
                table: "RoomMessageAttachments");

            migrationBuilder.AlterColumn<string>(
                name: "Url",
                table: "RoomMessageAttachments",
                type: "text",
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_RoomMessages_RoomId",
                table: "RoomMessages",
                column: "RoomId");
        }
    }
}
