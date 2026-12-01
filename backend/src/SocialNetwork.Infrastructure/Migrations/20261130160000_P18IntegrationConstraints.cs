using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SocialNetwork.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class P18IntegrationConstraints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_GroupCalls_CreatedByUserId",
                table: "GroupCalls",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_GroupCallParticipants_UserId",
                table: "GroupCallParticipants",
                column: "UserId");

            migrationBuilder.AddForeignKey(
                name: "FK_GroupCalls_Conversations_ConversationId",
                table: "GroupCalls",
                column: "ConversationId",
                principalTable: "Conversations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_GroupCalls_Users_CreatedByUserId",
                table: "GroupCalls",
                column: "CreatedByUserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_GroupCallParticipants_Users_UserId",
                table: "GroupCallParticipants",
                column: "UserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_GroupCallParticipants_Users_UserId",
                table: "GroupCallParticipants");

            migrationBuilder.DropForeignKey(
                name: "FK_GroupCalls_Users_CreatedByUserId",
                table: "GroupCalls");

            migrationBuilder.DropForeignKey(
                name: "FK_GroupCalls_Conversations_ConversationId",
                table: "GroupCalls");

            migrationBuilder.DropIndex(
                name: "IX_GroupCallParticipants_UserId",
                table: "GroupCallParticipants");

            migrationBuilder.DropIndex(
                name: "IX_GroupCalls_CreatedByUserId",
                table: "GroupCalls");
        }
    }
}
